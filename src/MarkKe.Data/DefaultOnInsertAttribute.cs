namespace MarkKe.Data;

/// <summary>
/// 新增資料時若該字串屬性為空，則由 DbContext 補上此預設值。
/// 屬性本身的 CLR 預設值保持為空字串，避免實體被當成 [FromQuery] 查詢條件時，預設值變成篩選條件。
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class DefaultOnInsertAttribute(string value) : Attribute
{
    public string Value { get; } = value;
}
