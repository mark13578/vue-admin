namespace MarkKe.Common.Exceptions;

public class ServiceException : Exception
{
    public int Code { get; }

    public ServiceException(string message, int code = 500) : base(message)
    {
        Code = code;
    }
}

public class UserPasswordNotMatchException : ServiceException
{
    public UserPasswordNotMatchException() : base("使用者帳號或密碼錯誤", 500) { }
}

public class CaptchaException : ServiceException
{
    public CaptchaException() : base("驗證碼錯誤", 500) { }
}

public class CaptchaExpireException : ServiceException
{
    public CaptchaExpireException() : base("驗證碼已過期", 500) { }
}
