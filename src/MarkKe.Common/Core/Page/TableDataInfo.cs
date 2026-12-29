namespace MarkKe.Common.Core.Page;

/// <summary>
/// 表格分頁資料物件（相容 MarkKe TableDataInfo）
/// </summary>
public class TableDataInfo
{
    public long Total { get; set; }
    public IEnumerable<object>? Rows { get; set; }
    public int Code { get; set; } = 200;
    public string Msg { get; set; } = "查詢成功";

    public TableDataInfo() { }

    public TableDataInfo(IEnumerable<object> list, long total)
    {
        Rows = list;
        Total = total;
        Code = 200;
        Msg = "查詢成功";
    }
}

public class PageQuery
{
    public int PageNum { get; set; } = 1;
    public int PageSize { get; set; } = 10;
    public string? OrderByColumn { get; set; }
    public string? IsAsc { get; set; }
}
