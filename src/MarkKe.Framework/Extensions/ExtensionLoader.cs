using System.Reflection;
using System.Runtime.Loader;
using Microsoft.Extensions.Configuration;

namespace MarkKe.Framework.Extensions;

/// <summary>已載入（或載入失敗）的模組。</summary>
public sealed class ExtensionInfo
{
    public string Name { get; init; } = "";
    public string Version { get; init; } = "";
    public string File { get; init; } = "";
    public Assembly? Assembly { get; init; }
    public IMarkKeExtension? Instance { get; init; }
    /// <summary>載入失敗的原因；成功為 null。</summary>
    public string? Error { get; set; }
}

/// <summary>掃描 <c>Extensions</c> 資料夾並載入模組。</summary>
public static class ExtensionLoader
{
    /// <summary>把隨主程式發行的內建模組，包成與外部 .dll 擴充相同的資訊。</summary>
    public static ExtensionInfo BuiltIn(IMarkKeExtension instance)
        => new() { Name = instance.Name, Version = instance.Version, File = "(內建)", Assembly = instance.GetType().Assembly, Instance = instance };

    /// <summary>
    /// 資料夾由 <c>Extensions:Path</c> 指定，預設為程式所在資料夾下的 <c>Extensions</c>。
    /// 每個模組可以直接放 .dll，或放在自己的子資料夾（<c>Extensions/Crm/Crm.dll</c>，相依的 .dll 放在同一個子資料夾）。
    /// <c>Extensions:Enabled=false</c> 可整個停用。
    /// </summary>
    public static List<ExtensionInfo> Load(IConfiguration configuration, Action<string>? log = null)
    {
        var result = new List<ExtensionInfo>();
        if (!configuration.GetValue("Extensions:Enabled", true)) return result;
        var dir = configuration["Extensions:Path"];
        if (string.IsNullOrWhiteSpace(dir)) dir = Path.Combine(AppContext.BaseDirectory, "Extensions");
        if (!Directory.Exists(dir)) return result;

        var files = new List<string>(Directory.GetFiles(dir, "*.dll"));
        foreach (var sub in Directory.GetDirectories(dir))
        {
            var main = Path.Combine(sub, Path.GetFileName(sub) + ".dll");
            if (File.Exists(main)) files.Add(main);
        }

        // 模組相依的 .dll（放在模組自己的資料夾）找不到時，從該資料夾解析
        var probeDirs = files.Select(Path.GetDirectoryName).Where(d => d is not null).Distinct().ToArray();
        AssemblyLoadContext.Default.Resolving += (_, name) =>
        {
            foreach (var d in probeDirs)
            {
                var candidate = Path.Combine(d!, name.Name + ".dll");
                if (File.Exists(candidate)) return AssemblyLoadContext.Default.LoadFromAssemblyPath(candidate);
            }
            return null;
        };

        foreach (var file in files.OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                var asm = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.GetFullPath(file));
                var types = asm.GetTypes().Where(t => t is { IsClass: true, IsAbstract: false } && typeof(IMarkKeExtension).IsAssignableFrom(t)).ToList();
                if (types.Count == 0) { log?.Invoke($"略過 {Path.GetFileName(file)}：沒有實作 IMarkKeExtension 的類別（可能是相依的函式庫）"); continue; }
                foreach (var t in types)
                {
                    var inst = (IMarkKeExtension)Activator.CreateInstance(t)!;
                    result.Add(new ExtensionInfo { Name = inst.Name, Version = inst.Version, File = file, Assembly = asm, Instance = inst });
                    log?.Invoke($"載入擴充模組：{inst.Name} {inst.Version}（{Path.GetFileName(file)}）");
                }
            }
            catch (Exception ex)
            {
                var msg = ex is ReflectionTypeLoadException rtl ? string.Join("; ", rtl.LoaderExceptions.Select(e => e?.Message)) : ex.Message;
                result.Add(new ExtensionInfo { Name = Path.GetFileNameWithoutExtension(file), File = file, Error = msg });
                log?.Invoke($"擴充模組載入失敗，已略過：{Path.GetFileName(file)} — {msg}");
            }
        }
        return result;
    }
}
