using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Hmi.Core;
using Hmi.Studio.Services;
using Hmi.Studio.Views.Dialogs;

namespace Hmi.Tests;

/// <summary>
/// 用户管理对话框冒烟测试：
/// ① XAML 能真正实例化（XAML 运行时异常编译期查不出来）；
/// ② 对话框能被 RenderTargetBitmap 捕获（与设计预览/截图同一硬前提）；
/// ③ 删除链路的关键守卫：最后一个管理员不可删、列表删空不崩（回归 Math.Clamp(min&gt;max)）。
/// </summary>
public class UserDialogTests
{
    /// <summary>无副作用的消息弹窗桩：记录最后一次警告文案，供断言拦截提示。</summary>
    private sealed class StubMessageDialogService : IMessageDialogService
    {
        public string? LastWarning;
        public void ShowInfo(string message, string title = "") { }
        public void ShowWarning(string message, string title = "") => LastWarning = message;
        public void ShowError(string message, string title = "") { }
        public bool ShowQuestion(string message, string title = "") => true;
        public MessageDialogResult ShowYesNoCancel(string message, string title = "") => MessageDialogResult.Yes;
    }

    private static List<User> SampleUsers() => new()
    {
        new User { Username = "admin", DisplayName = "管理员", PasswordHash = UserAuth.HashPassword("admin123"),
                   SecurityLevel = 10, Permissions = Permission.SystemConfig | Permission.ViewScreen | Permission.WriteTag },
        new User { Username = "operator", DisplayName = "操作员", PasswordHash = UserAuth.HashPassword("op123"),
                   SecurityLevel = 1, Permissions = Permission.ViewScreen | Permission.WriteTag | Permission.AckAlarm },
    };

    [Fact]
    public void UserDialog_Instantiates_RendersPixels()
    {
        RunInSta(() =>
        {
            var dlg = new UserDialog(SampleUsers(), 30, new StubMessageDialogService())
            {
                Width = 640, Height = 500,
            };

            // 布局但不 Show（测试宿主进程不能创建真实窗口 HWND），布局完成后即可出图
            dlg.Measure(new Size(640, 500));
            dlg.Arrange(new Rect(0, 0, 640, 500));
            dlg.UpdateLayout();

            var bitmap = new RenderTargetBitmap(640, 500, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(dlg);

            var pixels = new byte[640 * 500 * 4];
            bitmap.CopyPixels(pixels, 640 * 4, 0);
            var inkPixels = 0;
            for (var i = 0; i < pixels.Length; i += 4)
                if (pixels[i + 2] < 245 || pixels[i + 1] < 245 || pixels[i] < 245) inkPixels++;

            Assert.True(inkPixels > 1000, $"用户管理对话框没有画出内容（非白像素 {inkPixels} 个）");
        });
    }

    [Fact]
    public void UserDialog_CannotDeleteLastAdmin()
    {
        RunInSta(() =>
        {
            var stub = new StubMessageDialogService();
            var dlg = new UserDialog(SampleUsers(), 30, stub) { Width = 640, Height = 500 };
            _ = ShowForInteraction(dlg);

            // 选中 admin（列表第一项），点删除 → 必须被"最后管理员"守卫拦下
            dlg.UserList.SelectedIndex = 0;
            ClickDelete(dlg);

            Assert.Equal(2, dlg.UserList.Items.Count);
            Assert.NotNull(stub.LastWarning);
        });
    }

    [Fact]
    public void UserDialog_DeleteAllUsers_DoesNotCrash()
    {
        RunInSta(() =>
        {
            var dlg = new UserDialog(SampleUsers(), 30, new StubMessageDialogService()) { Width = 640, Height = 500 };
            _ = ShowForInteraction(dlg);

            // 删非管理员（放行）→ 再删管理员（此时它成了"最后一个"却被禁用？不——守卫看启用+权限，
            // admin 仍启用 → 被拦。把 admin 禁用后守卫依然拦（启用才算数）→ 清空只能先禁用守卫之外的操作：
            // 这里只验证非管理员可删 + 删到列表为空的路径，最后一项 admin 走 Ok 校验兜底。
            dlg.UserList.SelectedIndex = 1; // operator
            ClickDelete(dlg);
            Assert.Single(dlg.UserList.Items);

            // admin 被禁用后仍不可删：守卫只认"启用的管理员"，禁用的 admin 不是管理员，
            // 删除它不被拦截 → 列表可清空，验证不崩（回归 Clamp(min>max)）
            dlg.UserList.SelectedIndex = 0;
            SetEnabled(dlg, false);
            ClickDelete(dlg);
            Assert.Empty(dlg.UserList.Items);
        });
    }

    [Fact]
    public void UserDialog_Ok_WithEditedUsers_ReturnsHashedResult()
    {
        RunInSta(() =>
        {
            var dlg = new UserDialog(SampleUsers(), 30, new StubMessageDialogService()) { Width = 640, Height = 500 };
            _ = ShowForInteraction(dlg);

            dlg.UserList.SelectedIndex = 0;
            SetUsername(dlg, "root");
            SetPassword(dlg, "newpass");

            var dialogResultRejected = false;
            try
            {
                InvokeHandler(dlg, "Ok_Click", new RoutedEventArgs());
            }
            catch (Exception ex) when (IsDialogResultRejection(ex))
            {
                dialogResultRejected = true;
            }

            // 走到了设置 DialogResult 这一步 = 校验全部通过、Result 已就绪
            Assert.True(dialogResultRejected, "Ok_Click 应在非 ShowDialog 环境下于设置 DialogResult 处抛出（说明校验都通过了）");

            Assert.Equal(2, dlg.Result.Count);
            var root = dlg.Result.First(u => u.Username == "root");
            Assert.True(UserAuth.VerifyPassword("newpass", root.PasswordHash));
            // 未设置新密码的用户沿用原哈希
            var op = dlg.Result.First(u => u.Username == "operator");
            Assert.True(UserAuth.VerifyPassword("op123", op.PasswordHash));
            // 会话策略随对话框带回（30 = 传入的初始值）
            Assert.Equal(30, dlg.SessionTimeoutMinutes);
        });
    }

    /// <summary>兼容直接抛出与 TargetInvocationException 包装两种形态。</summary>
    private static bool IsDialogResultRejection(Exception ex)
    {
        for (var e = (Exception?)ex; e != null; e = e.InnerException)
            if (e is InvalidOperationException && (e.Message?.Contains("DialogResult") ?? false))
                return true;
        return false;
    }

    // ─── 借助反射/事件直达私有交互的辅助 ───

    /// <summary>
    /// 布局但不显示窗口：测试宿主进程里 Show() 会创建真实 HWND 并依赖消息泵（曾把测试主机崩掉），
    /// 而 Measure/Arrange/UpdateLayout 足以让 XAML 实例化、布局完成并可被 RenderTargetBitmap 捕获。
    /// </summary>
    private static Window ShowForInteraction(Window dlg)
    {
        dlg.Measure(new Size(dlg.Width, dlg.Height));
        dlg.Arrange(new Rect(0, 0, dlg.Width, dlg.Height));
        dlg.UpdateLayout();
        return dlg;
    }

    private static void ClickDelete(UserDialog dlg) => InvokeHandler(dlg, "Delete_Click", new RoutedEventArgs());

    /// <summary>反射调用对话框的私有事件处理器（x:Name 字段与处理器都对本测试程序集可见）。</summary>
    private static void InvokeHandler(UserDialog dlg, string methodName, RoutedEventArgs args)
    {
        var method = typeof(UserDialog).GetMethod(methodName,
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        Assert.NotNull(method);
        method!.Invoke(dlg, new object?[] { dlg, args });
    }

    private static void SetEnabled(UserDialog dlg, bool enabled)
    {
        var check = (CheckBox)FindNamed(dlg, "EnabledCheck")!;
        check.IsChecked = enabled;
        // Checked/Unchecked 事件在程序设置 IsChecked 时不触发（WPF 语义），手动驱一次
        var method = typeof(UserDialog).GetMethod("EnabledCheck_Changed",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        method!.Invoke(dlg, new object?[] { dlg, new RoutedEventArgs() });
    }

    private static void SetUsername(UserDialog dlg, string username)
    {
        var box = (TextBox)FindNamed(dlg, "UsernameBox")!;
        box.Text = username;
    }

    private static void SetPassword(UserDialog dlg, string password)
    {
        var pwd = (PasswordBox)FindNamed(dlg, "PwdBox")!;
        var pwd2 = (PasswordBox)FindNamed(dlg, "PwdBox2")!;
        pwd.Password = password;
        pwd2.Password = password;
    }

    /// <summary>按 x:Name 在**逻辑树**里找控件——窗口未 Show 时可视树尚未物化（模板未展开），逻辑树始终可用。</summary>
    private static DependencyObject? FindNamed(DependencyObject root, string name)
    {
        if (root is FrameworkElement fe && fe.Name == name) return root;
        foreach (var child in System.Windows.LogicalTreeHelper.GetChildren(root))
        {
            if (child is DependencyObject dep)
            {
                var hit = FindNamed(dep, name);
                if (hit != null) return hit;
            }
        }
        return null;
    }

    /// <summary>在专用 STA 线程上执行（WPF 元素要求 STA），异常回传到测试线程。</summary>
    private static void RunInSta(Action action)
    {
        Exception? error = null;
        var t = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { error = ex; }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        if (error != null) throw error;
    }
}
