namespace Hmi.Core;

/// <summary>权限级别</summary>
public enum Permission
{
    ViewScreen = 1,
    EditScreen = 2,
    WriteTag   = 4,
    AckAlarm   = 8,
    ManageRecipe = 16,
    SystemConfig = 32,
    ExitKiosk    = 64
}

/// <summary>用户帐号</summary>
public sealed class User
{
    public string Username { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string PasswordHash { get; set; } = ""; // PBKDF2 + Salt
    public int SecurityLevel { get; set; } = 1;     // 0=匿名, 1=操作员, 5=工程师, 10=管理员
    public Permission Permissions { get; set; } = Permission.ViewScreen;
    public bool Enabled { get; set; } = true;
}
