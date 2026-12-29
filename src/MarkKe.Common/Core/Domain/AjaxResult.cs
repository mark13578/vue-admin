using System.Text.Json.Serialization;

namespace MarkKe.Common.Core.Domain;

/// <summary>
/// 操作結果回傳物件（完全相容 MarkKe AjaxResult 格式）
/// </summary>
public class AjaxResult : Dictionary<string, object?>
{
    public const string CodeTag = "code";
    public const string MsgTag = "msg";
    public const string DataTag = "data";

    public AjaxResult() { }

    public AjaxResult(int code, string msg)
    {
        this[CodeTag] = code;
        this[MsgTag] = msg;
    }

    public AjaxResult(int code, string msg, object? data)
    {
        this[CodeTag] = code;
        this[MsgTag] = msg;
        if (data is not null)
        {
            this[DataTag] = data;
        }
    }

    public static AjaxResult Success() => Success("操作成功");

    public static AjaxResult Success(object? data) => Success("操作成功", data);

    public static AjaxResult Success(string msg) => Success(msg, null);

    public static AjaxResult Success(string msg, object? data) => new(200, msg, data);

    public static AjaxResult Warn(string msg) => Warn(msg, null);

    public static AjaxResult Warn(string msg, object? data) => new(601, msg, data);

    public static AjaxResult Error() => Error("操作失敗");

    public static AjaxResult Error(string msg) => Error(msg, null);

    public static AjaxResult Error(string msg, object? data) => new(500, msg, data);

    public static AjaxResult Error(int code, string msg) => new(code, msg, null);

    public AjaxResult Put(string key, object? value)
    {
        this[key] = value;
        return this;
    }
}
