using System.Text.Json;
using System.Text.Json.Serialization;

namespace MarkKe.Common.Abstractions;

/// <summary>
/// 租戶的登入原則：驗證碼、註冊、密碼規則、密碼有效期、登入失敗鎖定。
/// 以 JSON 存在 sys_login_policy；欄位缺少就用這裡的預設值，所以之後可以直接新增設定項目。
/// 預設值刻意與舊版行為一致（長度 5–20、不限制字元、失敗 5 次鎖 10 分鐘），升級不會讓既有帳號突然不能登入。
/// </summary>
public class LoginPolicy
{
    // ---- 登入 ----
    /// <summary>登入與註冊是否需要驗證碼。</summary>
    public bool CaptchaEnabled { get; set; } = true;
    /// <summary>登入頁是否開放自助註冊（註冊的帳號沒有任何角色）。</summary>
    public bool RegisterEnabled { get; set; }
    /// <summary>連續登入失敗幾次後鎖定帳號；0 表示不鎖定。</summary>
    public int MaxLoginFailures { get; set; } = 5;
    /// <summary>鎖定幾分鐘。</summary>
    public int LockoutMinutes { get; set; } = 10;

    // ---- 密碼規則 ----
    public int MinLength { get; set; } = 5;
    public int MaxLength { get; set; } = 20;
    public bool RequireLetter { get; set; }
    public bool RequireDigit { get; set; }
    public bool RequireUpperAndLower { get; set; }
    public bool RequireSpecial { get; set; }
    /// <summary>管理員新增使用者但沒填密碼時使用的初始密碼。</summary>
    public string InitialPassword { get; set; } = "123456";
    /// <summary>管理員新增使用者或重設密碼後，使用者第一次登入必須先改密碼。</summary>
    public bool ForceChangeInitialPassword { get; set; }
    /// <summary>密碼幾天內必須更新；0 表示不限制。</summary>
    public int PasswordValidDays { get; set; }

    public const int MaxAllowedLength = 64;

    [JsonIgnore]
    public static LoginPolicy Default => new();

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    /// <summary>解析失敗或空白一律回傳預設值，不讓壞掉的設定擋住登入。</summary>
    public static LoginPolicy FromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new LoginPolicy();
        try { return JsonSerializer.Deserialize<LoginPolicy>(json, Json) ?? new LoginPolicy(); }
        catch (JsonException) { return new LoginPolicy(); }
    }

    /// <summary>檢查設定本身是否合理（儲存前呼叫）；不合理回傳訊息，合理回傳 null。</summary>
    public string? Validate()
    {
        if (MinLength is < 1 or > MaxAllowedLength) return $"密碼最小長度必須介於 1 和 {MaxAllowedLength} 之間";
        if (MaxLength < MinLength || MaxLength > MaxAllowedLength) return $"密碼最大長度必須介於最小長度和 {MaxAllowedLength} 之間";
        var needed = (RequireLetter ? 1 : 0) + (RequireDigit ? 1 : 0) + (RequireSpecial ? 1 : 0);
        if (RequireUpperAndLower) needed++;
        if (MinLength < needed) return $"目前勾選的字元種類至少需要 {needed} 個字元，最小長度不能小於它";
        if (PasswordValidDays is < 0 or > 3650) return "密碼有效天數必須介於 0 和 3650 之間";
        if (MaxLoginFailures is < 0 or > 100) return "登入失敗次數必須介於 0 和 100 之間（0 表示不鎖定）";
        if (MaxLoginFailures > 0 && LockoutMinutes is < 1 or > 1440) return "鎖定時間必須介於 1 和 1440 分鐘之間";
        if (string.IsNullOrEmpty(InitialPassword)) return "初始密碼不能為空";
        return CheckPassword(InitialPassword) is { } why ? "初始密碼不符合上面的密碼規則：" + why : null;
    }

    /// <summary>密碼是否符合規則；符合回傳 null，不符回傳原因（繁體中文，可直接顯示給使用者）。</summary>
    public string? CheckPassword(string? password)
    {
        if (string.IsNullOrEmpty(password)) return "密碼不能為空";
        if (password.Length < MinLength || password.Length > MaxLength) return $"密碼長度必須介於 {MinLength} 和 {MaxLength} 個字元之間";
        if (RequireLetter && !password.Any(char.IsLetter)) return "密碼必須包含英文字母";
        if (RequireUpperAndLower && !(password.Any(char.IsUpper) && password.Any(char.IsLower))) return "密碼必須同時包含大寫與小寫英文字母";
        if (RequireDigit && !password.Any(char.IsDigit)) return "密碼必須包含數字";
        if (RequireSpecial && !password.Any(c => !char.IsLetterOrDigit(c) && !char.IsWhiteSpace(c))) return "密碼必須包含特殊符號";
        return null;
    }

    /// <summary>一句話描述密碼規則，給註冊頁、設定頁顯示。</summary>
    public string DescribePasswordRule()
    {
        var parts = new List<string> { $"{MinLength}–{MaxLength} 個字元" };
        if (RequireLetter) parts.Add("含英文字母");
        if (RequireUpperAndLower) parts.Add("含大小寫");
        if (RequireDigit) parts.Add("含數字");
        if (RequireSpecial) parts.Add("含特殊符號");
        return string.Join("、", parts);
    }

    /// <summary>
    /// 這個使用者登入後是否必須先改密碼。
    /// 沒有密碼更新時間代表「管理員設定的初始密碼」（本人從未自己改過）；有時間且超過有效天數代表過期。
    /// </summary>
    public bool IsPasswordChangeRequired(DateTime? passwordUpdatedUtc, DateTime nowUtc)
    {
        if (passwordUpdatedUtc is null) return ForceChangeInitialPassword;
        return PasswordValidDays > 0 && nowUtc - passwordUpdatedUtc.Value > TimeSpan.FromDays(PasswordValidDays);
    }
}
