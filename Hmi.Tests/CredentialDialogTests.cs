using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Hmi.Core;
using Hmi.Engine;
using System.IO;
using Hmi.Runtime.Views.Dialogs;

namespace Hmi.Tests;

/// <summary>
/// 凭证对话框（登录/管理员验证共用 UI）冒烟测试：
/// 登录模式——账号下拉只列启用用户、可渲染出图、选中账号+密码可走通登录、密码错误出错误提示；
/// 验证模式——账号下拉只列持有所需权限的启用用户、验证成功不改变登录状态。
/// </summary>
public class CredentialDialogTests
{
    private static IAuthService CreateAuth()
    {
        var auth = new AuthService();
        auth.Initialize(new List<User>
        {
            new() { Username = "admin", DisplayName = "管理员", PasswordHash = UserAuth.HashPassword("admin123"),
                    SecurityLevel = 10, Permissions = Permission.SystemConfig },
            new() { Username = "operator", DisplayName = "操作员", PasswordHash = UserAuth.HashPassword("op123"),
                    SecurityLevel = 1, Permissions = Permission.ViewScreen },
            new() { Username = "ghost", DisplayName = "禁用号", PasswordHash = UserAuth.HashPassword("x"),
                    SecurityLevel = 1, Enabled = false, Permissions = Permission.ViewScreen },
        }, 30);
        return auth;
    }

    // ─────────────── 登录模式 ───────────────

    [Fact]
    public void Login_ComboListsEnabledUsersOnly_Renders()
    {
        RunInSta(() =>
        {
            using var auth = CreateAuth();
            var dlg = new CredentialDialog(auth) { Width = 480, Height = 360 };

            // 只列启用的 2 个账号，禁用号不出现；按账号名排序 admin 在前
            var combo = (ComboBox)FindNamed(dlg, "UserCombo")!;
            Assert.Equal(2, combo.Items.Count);
            var firstTag = ((ComboBoxItem)combo.Items[0]!).Tag as string;
            Assert.Equal("admin", firstTag);

            // 能被 RenderTargetBitmap 捕获（与设计预览/截图同一硬前提）
            dlg.Measure(new Size(480, 360));
            dlg.Arrange(new Rect(0, 0, 480, 360));
            dlg.UpdateLayout();
            var bitmap = new RenderTargetBitmap(480, 360, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(dlg);
            var pixels = new byte[480 * 360 * 4];
            bitmap.CopyPixels(pixels, 480 * 4, 0);
            var ink = 0;
            for (var i = 0; i < pixels.Length; i += 4)
                if (pixels[i + 2] < 245 || pixels[i + 1] < 245 || pixels[i] < 245) ink++;
            Assert.True(ink > 1000, $"凭证对话框没有画出内容（非白像素 {ink} 个）");
        });
    }

    [Fact]
    public void Login_PickedAccount_CanLogin()
    {
        RunInSta(() =>
        {
            using var auth = CreateAuth();
            var dlg = new CredentialDialog(auth) { Width = 480, Height = 360 };
            var combo = (ComboBox)FindNamed(dlg, "UserCombo")!;
            var pwd = (PasswordBox)FindNamed(dlg, "PwdBox")!;

            combo.SelectedIndex = 1; // operator（下拉第 2 项）
            pwd.Password = "op123";

            // 登录成功路径在设置 DialogResult 处抛出（窗口不是 ShowDialog 打开的，WPF 语义），
            // 捕获后以会话状态为准断言
            try
            {
                InvokeOk(dlg);
            }
            catch (Exception ex)
            {
                if (!IsDialogResultRejection(ex)) throw;
            }

            Assert.True(auth.IsLoggedIn);
            Assert.Equal("operator", auth.CurrentUser?.Username);
        });
    }

    [Fact]
    public void Login_WrongPassword_ShowsErrorNotLoggedIn()
    {
        RunInSta(() =>
        {
            using var auth = CreateAuth();
            var dlg = new CredentialDialog(auth) { Width = 480, Height = 360 };
            var combo = (ComboBox)FindNamed(dlg, "UserCombo")!;
            var pwd = (PasswordBox)FindNamed(dlg, "PwdBox")!;

            combo.SelectedIndex = 0;
            pwd.Password = "wrong";
            InvokeOk(dlg); // 失败路径不设置 DialogResult，不会抛

            Assert.False(auth.IsLoggedIn);
            var error = (TextBlock)FindNamed(dlg, "ErrorText")!;
            Assert.NotEqual(Visibility.Collapsed, error.Visibility);
        });
    }

    // ─────────────── 验证模式 ───────────────

    [Fact]
    public void Verify_ComboListsOnlyEnabledUsersWithRequiredPermission()
    {
        RunInSta(() =>
        {
            using var auth = CreateAuth();
            var dlg = new CredentialDialog(auth, Permission.SystemConfig, "退出运行系统需要管理员验证")
            { Width = 480, Height = 420 };

            // operator 启用但没有系统配置权限、ghost 已禁用：都不出现
            var combo = (ComboBox)FindNamed(dlg, "UserCombo")!;
            Assert.Single(combo.Items);
            Assert.Equal("admin", ((ComboBoxItem)combo.Items[0]!).Tag as string);

            // 场景说明与语义脚注只在验证模式出现
            var prompt = (TextBlock)FindNamed(dlg, "PromptText")!;
            var foot = (TextBlock)FindNamed(dlg, "FootNote")!;
            Assert.Equal(Visibility.Visible, prompt.Visibility);
            Assert.Equal(Visibility.Visible, foot.Visibility);
        });
    }

    [Fact]
    public void Verify_CorrectPassword_Succeeds_WithoutChangingSession()
    {
        RunInSta(() =>
        {
            using var auth = CreateAuth();
            var dlg = new CredentialDialog(auth, Permission.SystemConfig, "退出运行系统需要管理员验证");
            var pwd = (PasswordBox)FindNamed(dlg, "PwdBox")!;
            pwd.Password = "admin123";

            // 成功路径同样在 DialogResult 处抛（非 ShowDialog 环境），捕获后以会话状态断言
            try
            {
                InvokeOk(dlg);
            }
            catch (Exception ex)
            {
                if (!IsDialogResultRejection(ex)) throw;
            }

            // 验证模式只做一次性校验：不登录、不改会话
            Assert.False(auth.IsLoggedIn);
        });
    }

    [Fact]
    public void Verify_WrongPassword_ShowsError_KeepsSession()
    {
        RunInSta(() =>
        {
            using var auth = CreateAuth();
            var dlg = new CredentialDialog(auth, Permission.SystemConfig, "退出运行系统需要管理员验证");
            var pwd = (PasswordBox)FindNamed(dlg, "PwdBox")!;
            pwd.Password = "wrong";
            InvokeOk(dlg); // 失败路径不设置 DialogResult，不会抛

            Assert.False(auth.IsLoggedIn);
            var error = (TextBlock)FindNamed(dlg, "ErrorText")!;
            Assert.NotEqual(Visibility.Collapsed, error.Visibility);
        });
    }

    private static void InvokeOk(CredentialDialog dlg)
    {
        var method = typeof(CredentialDialog).GetMethod("Ok_Click",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        Assert.NotNull(method);
        method!.Invoke(dlg, new object?[] { dlg, new RoutedEventArgs() });
    }

    /// <summary>DialogResult 拒绝（非 ShowDialog 环境）判定：兼容直接抛出与包装两种形态。</summary>
    private static bool IsDialogResultRejection(Exception ex)
    {
        for (var e = (Exception?)ex; e != null; e = e.InnerException)
            if (e is InvalidOperationException && (e.Message?.Contains("DialogResult") ?? false))
                return true;
        return false;
    }

    /// <summary>按 x:Name 在逻辑树里找控件（窗口未 Show 时可视树未物化）。</summary>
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
