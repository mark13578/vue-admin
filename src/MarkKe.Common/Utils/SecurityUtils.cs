namespace MarkKe.Common.Utils;

public static class SecurityUtils
{
    public static string HashPassword(string password)
        => BCrypt.Net.BCrypt.HashPassword(password, workFactor: 10);

    public static bool VerifyPassword(string rawPassword, string encodedPassword)
    {
        if (string.IsNullOrWhiteSpace(rawPassword) || string.IsNullOrWhiteSpace(encodedPassword))
            return false;
        try
        {
            return BCrypt.Net.BCrypt.Verify(rawPassword, encodedPassword);
        }
        catch
        {
            return false;
        }
    }

    public static bool IsAdmin(long? userId) => userId == 1L;
}
