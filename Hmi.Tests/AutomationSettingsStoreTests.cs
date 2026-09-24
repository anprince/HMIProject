using Hmi.Automation;

namespace Hmi.Tests;

/// <summary>
/// 自动化设置存储：按角色分文件、分角色默认值、手改友好的解析、旧文件迁移。
/// </summary>
/// <remarks>
/// 三个自动化文件类测试共用 <see cref="TestDirectoryFixture.Collection"/>：静态目录覆盖是进程级的，
/// 不同测试类并行会互相干扰（xUnit 默认按类并行）。
/// </remarks>
[Collection(TestDirectoryFixture.Collection)]
public class AutomationSettingsStoreTests
{
    [Fact]
    public void LoadForStartup_Studio_NoFile_DisabledReadOnly()
    {
        TestDirectoryFixture.WithTempDirectory(dir =>
        {
            var o = AutomationSettingsStore.LoadForStartup(AutomationRoles.Studio);

            Assert.False(o.Enable);                                    // Studio 默认关闭
            Assert.Equal(AutomationPermissions.Read, o.Permissions);    // 默认只读
            Assert.Equal(AutomationRoles.Studio, o.Role);
            Assert.False(string.IsNullOrEmpty(o.Token));                // 每次启动都生成新令牌
            Assert.False(File.Exists(AutomationSettingsStore.PathFor(AutomationRoles.Studio)));   // 不写盘
        });
    }

    [Fact]
    public void LoadForStartup_Runtime_NoFile_EnabledReadOnlyAndWritesEditableTemplate()
    {
        TestDirectoryFixture.WithTempDirectory(dir =>
        {
            var o = AutomationSettingsStore.LoadForStartup(AutomationRoles.Runtime);

            Assert.True(o.Enable);                                     // 运行端默认打开
            Assert.Equal(AutomationPermissions.Read, o.Permissions);    // 但只读
            Assert.False(o.Permissions.HasFlag(AutomationPermissions.WriteRuntime));

            // 落一份可直接手改的模板：字段说明写在文件里（运行端没有设置界面）
            var path = AutomationSettingsStore.PathFor(AutomationRoles.Runtime);
            Assert.True(File.Exists(path));
            var text = File.ReadAllText(path);
            Assert.Contains("_note", text);
            Assert.Contains("permissions", text);
        });
    }

    [Fact]
    public void SaveThenLoad_RoundTripsExceptToken()
    {
        TestDirectoryFixture.WithTempDirectory(dir =>
        {
            AutomationSettingsStore.Save(new AutomationOptions
            {
                Enable = true,
                Port = 51234,
                Permissions = AutomationPermissions.Read | AutomationPermissions.WriteRuntime,
                Token = "should-not-be-persisted",
                Role = AutomationRoles.Studio,
            });

            var o = AutomationSettingsStore.LoadForStartup(AutomationRoles.Studio);

            Assert.True(o.Enable);
            Assert.Equal(51234, o.Port);
            Assert.True(o.Permissions.HasFlag(AutomationPermissions.WriteRuntime));
            Assert.False(o.Permissions.HasFlag(AutomationPermissions.WriteProject));
            Assert.NotEqual("should-not-be-persisted", o.Token);        // 令牌不落盘
            Assert.False(string.IsNullOrEmpty(o.Token));
        });
    }

    [Fact]
    public void Save_RolesDoNotInterfere()
    {
        TestDirectoryFixture.WithTempDirectory(dir =>
        {
            AutomationSettingsStore.Save(new AutomationOptions
            {
                Enable = true, Port = 5111, Token = "t", Role = AutomationRoles.Studio,
                Permissions = AutomationPermissions.Read | AutomationPermissions.WriteProject,
            });
            AutomationSettingsStore.Save(new AutomationOptions
            {
                Enable = true, Port = 5222, Token = "t", Role = AutomationRoles.Runtime,
                Permissions = AutomationPermissions.Read,
            });

            var studio = AutomationSettingsStore.LoadForStartup(AutomationRoles.Studio);
            var runtime = AutomationSettingsStore.LoadForStartup(AutomationRoles.Runtime);

            // 勾了「写入工程」不再连带影响运行端（拆分前是同一份文件，必然串味）
            Assert.Equal(5111, studio.Port);
            Assert.True(studio.Permissions.HasFlag(AutomationPermissions.WriteProject));
            Assert.Equal(5222, runtime.Port);
            Assert.False(runtime.Permissions.HasFlag(AutomationPermissions.WriteProject));
            Assert.True(runtime.Permissions.HasFlag(AutomationPermissions.Read));
        });
    }

    [Fact]
    public void LoadForStartup_CorruptedFile_FallsBackToSafeDefault()
    {
        TestDirectoryFixture.WithTempDirectory(dir =>
        {
            File.WriteAllText(AutomationSettingsStore.PathFor(AutomationRoles.Studio), "{ this is not json");

            var o = AutomationSettingsStore.LoadForStartup(AutomationRoles.Studio);

            Assert.False(o.Enable);                                     // 配置损坏 → 安全默认（关闭）
            Assert.Equal(AutomationPermissions.Read, o.Permissions);
        });
    }

    [Fact]
    public void LoadForStartup_Studio_AdoptsLegacySharedFileOnce()
    {
        TestDirectoryFixture.WithTempDirectory(dir =>
        {
            File.WriteAllText(AutomationSettingsStore.LegacyPath,
                """{"enable":true,"port":51234,"permissions":"Read, WriteProject"}""");

            var o = AutomationSettingsStore.LoadForStartup(AutomationRoles.Studio);

            // 旧版共用文件是 Studio 设置页写出来的，由 Studio 一次性采纳
            Assert.True(o.Enable);
            Assert.Equal(51234, o.Port);
            Assert.True(o.Permissions.HasFlag(AutomationPermissions.WriteProject));
            Assert.True(File.Exists(AutomationSettingsStore.PathFor(AutomationRoles.Studio)));
            Assert.False(File.Exists(AutomationSettingsStore.LegacyPath));   // 迁移后删除，避免残留误导
        });
    }

    [Fact]
    public void LoadForStartup_Runtime_IgnoresLegacySharedFile()
    {
        TestDirectoryFixture.WithTempDirectory(dir =>
        {
            File.WriteAllText(AutomationSettingsStore.LegacyPath,
                """{"enable":false,"port":51234,"permissions":"WriteProject"}""");

            var o = AutomationSettingsStore.LoadForStartup(AutomationRoles.Runtime);

            Assert.True(o.Enable);                                      // 自己的默认：打开
            Assert.Equal(0, o.Port);                                    // 不继承旧端口（两端共用固定端口会绑定失败）
            Assert.False(o.Permissions.HasFlag(AutomationPermissions.WriteProject));
            Assert.True(File.Exists(AutomationSettingsStore.LegacyPath));
        });
    }

    [Fact]
    public void LoadForStartup_HandEditedFile_ParsesStringPermissionsCommentsAndEmpty()
    {
        TestDirectoryFixture.WithTempDirectory(dir =>
        {
            // 手改友好：权限写成逗号分隔字符串、允许多余注释与尾逗号
            File.WriteAllText(AutomationSettingsStore.PathFor(AutomationRoles.Runtime), """
                {
                  // 只读 + 可写运行时变量
                  "enable": true,
                  "port": 0,
                  "permissions": "Read, WriteRuntime",
                }
                """);

            var o = AutomationSettingsStore.LoadForStartup(AutomationRoles.Runtime);

            Assert.True(o.Enable);
            Assert.True(o.Permissions.HasFlag(AutomationPermissions.Read));
            Assert.True(o.Permissions.HasFlag(AutomationPermissions.WriteRuntime));
        });
    }

    [Fact]
    public void LoadForStartup_EmptyPermissions_KeepsReadFloor()
    {
        TestDirectoryFixture.WithTempDirectory(dir =>
        {
            File.WriteAllText(AutomationSettingsStore.PathFor(AutomationRoles.Runtime),
                """{"enable":true,"port":0,"permissions":""}""");

            var o = AutomationSettingsStore.LoadForStartup(AutomationRoles.Runtime);

            // 空权限会让端点连得上却每个工具都报无权限——与设置页同一条规则：至少保留只读
            Assert.Equal(AutomationPermissions.Read, o.Permissions);
        });
    }

    [Fact]
    public void GenerateToken_IsUrlSafeAndUnique()
    {
        var a = AutomationSettingsStore.GenerateToken();
        var b = AutomationSettingsStore.GenerateToken();

        Assert.NotEqual(a, b);
        Assert.DoesNotContain("+", a);
        Assert.DoesNotContain("/", a);
        Assert.DoesNotContain("=", a);
        Assert.True(a.Length >= 40);   // 32 字节 Base64Url ≈ 43 字符
    }
}
