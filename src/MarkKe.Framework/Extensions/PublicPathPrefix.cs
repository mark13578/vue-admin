namespace MarkKe.Framework.Extensions;

/// <summary>
/// 擴充模組要對外公開的網址前綴（例如部落格的 <c>/blog</c>）。啟用前端託管時，沒有 <c>/prod-api</c> 前綴的網址預設都交給前端單頁應用，
/// 登記在這裡的前綴則直接交給模組的 Controller 處理（匿名可存取，Controller 自己標 <c>[AllowAnonymous]</c>）。
/// 註冊方式：<c>services.AddSingleton(new PublicPathPrefix("/blog"))</c>。
/// </summary>
public sealed record PublicPathPrefix(string Prefix);
