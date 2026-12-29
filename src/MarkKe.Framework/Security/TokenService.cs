using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;
using MarkKe.Common.Abstractions;
using MarkKe.Common.Constants;

namespace MarkKe.Framework.Security;

public class TokenService
{
    private readonly IConfiguration _config;
    private readonly ICacheService _cache;

    public TokenService(IConfiguration config, ICacheService cache)
    {
        _config = config;
        _cache = cache;
    }

    private string Secret => _config["Jwt:Secret"] ?? "MarkKe-Vue-Net10-Default-Super-Secret-Key-At-Least-32-Chars!";
    private int ExpireMinutes => int.TryParse(_config["Jwt:ExpireMinutes"], out var m) ? m : 30;
    private string HeaderName => _config["Jwt:Header"] ?? "Authorization";

    public async Task<string> CreateTokenAsync(LoginUser loginUser, HttpContext? httpContext = null)
    {
        var tokenKey = Guid.NewGuid().ToString("N");
        loginUser.Token = tokenKey;

        if (httpContext is not null)
        {
            loginUser.Ipaddr = httpContext.Connection.RemoteIpAddress?.ToString() ?? "127.0.0.1";
            var ua = httpContext.Request.Headers.UserAgent.ToString();
            loginUser.Browser = ParseBrowser(ua);
            loginUser.Os = ParseOs(ua);
            loginUser.LoginLocation = "內網IP";
        }

        await RefreshTokenAsync(loginUser);

        var claims = new[]
        {
            new Claim(MarkKeConstants.LoginUserKey, tokenKey),
            new Claim(MarkKeConstants.JwtUserId, loginUser.UserId.ToString()),
            new Claim(MarkKeConstants.JwtUserName, loginUser.User.UserName)
        };

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(Secret));
        var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
        var jwt = new JwtSecurityToken(claims: claims, signingCredentials: creds);
        return new JwtSecurityTokenHandler().WriteToken(jwt);
    }

    public async Task RefreshTokenAsync(LoginUser loginUser)
    {
        var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        loginUser.LoginTime = nowMs;
        loginUser.ExpireTime = nowMs + ExpireMinutes * 60_000L;
        await _cache.SetAsync(GetTokenKey(loginUser.Token), loginUser, TimeSpan.FromMinutes(ExpireMinutes));
    }

    public async Task<LoginUser?> GetLoginUserAsync(HttpContext httpContext)
    {
        var token = ExtractToken(httpContext);
        if (string.IsNullOrWhiteSpace(token)) return null;

        try
        {
            var handler = new JwtSecurityTokenHandler();
            var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(Secret));
            var principal = handler.ValidateToken(token, new TokenValidationParameters
            {
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = key,
                ValidateIssuer = false,
                ValidateAudience = false,
                ValidateLifetime = false
            }, out _);

            var uuid = principal.FindFirst(MarkKeConstants.LoginUserKey)?.Value;
            if (string.IsNullOrWhiteSpace(uuid)) return null;

            return await _cache.GetAsync<LoginUser>(GetTokenKey(uuid));
        }
        catch
        {
            return null;
        }
    }

    public async Task VerifyTokenAsync(LoginUser loginUser)
    {
        var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (loginUser.ExpireTime - nowMs <= 20 * 60_000L)
        {
            await RefreshTokenAsync(loginUser);
        }
    }

    public async Task DelLoginUserAsync(string tokenKey)
    {
        if (!string.IsNullOrWhiteSpace(tokenKey))
        {
            await _cache.RemoveAsync(GetTokenKey(tokenKey));
        }
    }

    public string? ExtractToken(HttpContext httpContext)
    {
        var auth = httpContext.Request.Headers[HeaderName].ToString();
        if (!string.IsNullOrWhiteSpace(auth) && auth.StartsWith(MarkKeConstants.TokenPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return auth[MarkKeConstants.TokenPrefix.Length..].Trim();
        }
        return null;
    }

    public static string GetTokenKey(string uuid) => MarkKeConstants.LoginTokenKey + uuid;

    public static string ParseBrowser(string ua)
    {
        if (string.IsNullOrEmpty(ua)) return "Unknown";
        if (ua.Contains("Edg/", StringComparison.OrdinalIgnoreCase)) return "Edge";
        if (ua.Contains("Chrome/", StringComparison.OrdinalIgnoreCase)) return "Chrome";
        if (ua.Contains("Firefox/", StringComparison.OrdinalIgnoreCase)) return "Firefox";
        if (ua.Contains("Safari/", StringComparison.OrdinalIgnoreCase)) return "Safari";
        return "Other";
    }

    public static string ParseOs(string ua)
    {
        if (string.IsNullOrEmpty(ua)) return "Unknown";
        if (ua.Contains("Windows", StringComparison.OrdinalIgnoreCase)) return "Windows";
        if (ua.Contains("Mac OS", StringComparison.OrdinalIgnoreCase)) return "macOS";
        if (ua.Contains("Linux", StringComparison.OrdinalIgnoreCase)) return "Linux";
        if (ua.Contains("Android", StringComparison.OrdinalIgnoreCase)) return "Android";
        if (ua.Contains("iPhone", StringComparison.OrdinalIgnoreCase)) return "iOS";
        return "Other";
    }
}
