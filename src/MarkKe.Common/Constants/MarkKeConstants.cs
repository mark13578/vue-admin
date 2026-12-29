namespace MarkKe.Common.Constants;

public static class MarkKeConstants
{
    public const string Success = "0";
    public const string Fail = "1";
    public const string Normal = "0";
    public const string Disable = "1";
    public const string DelFlagExist = "0";
    public const string DelFlagDeleted = "2";

    public const string TokenPrefix = "Bearer ";
    public const string LoginUserKey = "login_user_key";
    public const string JwtUserId = "userid";
    public const string JwtUserName = "username";

    public const string CaptchaCodeKey = "captcha_codes:";
    public const string LoginTokenKey = "login_tokens:";
    public const string SysConfigKey = "sys_config:";
    public const string SysDictKey = "sys_dict:";
    public const string PwdErrCntKey = "pwd_err_cnt:";

    public const string TypeDir = "M";
    public const string TypeMenu = "C";
    public const string TypeButton = "F";

    public const int YesFrame = 0;
    public const int NoFrame = 1;

    public const string Layout = "Layout";
    public const string ParentView = "ParentView";
    public const string InnerLink = "InnerLink";

    public const string Unique = "0";
    public const string NotUnique = "1";

    public const string AllPermission = "*:*:*";
    public const string SuperAdmin = "admin";
}

public static class HttpStatusConstants
{
    public const int Success = 200;
    public const int Created = 201;
    public const int BadRequest = 400;
    public const int Unauthorized = 401;
    public const int Forbidden = 403;
    public const int NotFound = 404;
    public const int Error = 500;
    public const int Warn = 601;
}
