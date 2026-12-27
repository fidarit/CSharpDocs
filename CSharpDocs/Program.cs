using System.Reflection;
using CSharpDocs;
using CSharpDocs.Data;
using CSharpDocs.Storage;
using CSharpDocs.Web;

// Универсальный сервер документации .NET-сборок (Native AOT).
//
// Источники: -xml (готовая документация) либо -nupkg (XML и DLL берутся из
// NuGet-пакета). Наследование, перечисления и методы-расширения читаются из
// метаданных сборки. Комментарии — в SQLite.

var options = Options.FromArgs(args);
var model = LoadModel(options);
model.Title = options.Title;
model.Meta.XmlSize = options.Xml.Length;
model.Meta.DllSize = options.Dll.Length;
model.Meta.PackageId = options.PackageId;
model.Meta.PackageVersion = options.PackageVersion;
model.Meta.PackageDescription = options.PackageDescription;
model.Meta.Authors = options.PackageAuthors;
options.ReleaseSourceData();
Console.WriteLine(string.Format(UiLanguage.Translate("loaded_types", options.DefaultLanguage), model.Types.Count));

using var store = options.CommentsEnabled ? new CommentStore(options.DbPath) : null;
var docsServer = new DocsServer(model, store, LoadStatic(), options.McpReadOnly, options.CommentAdminKey);
var mcpService = new McpService(docsServer, options.McpEnabled, options.McpReadOnly);
var builder = WebApplication.CreateSlimBuilder(args);
builder.WebHost.UseUrls(options.Urls);
mcpService.Configure(builder);

var app = builder.Build();
app.Use(async (context, next) =>
{
    await UiLanguage.UseAsync(options.DefaultLanguage, next);
});
docsServer.Map(app);
mcpService.Map(app);

Console.WriteLine(string.Format(UiLanguage.Translate("documentation_available", options.DefaultLanguage), options.Urls));
app.Run();

static Dictionary<string, byte[]> LoadStatic()
{
    var result = new Dictionary<string, byte[]>(StringComparer.Ordinal);
    var assembly = Assembly.GetExecutingAssembly();
    foreach (var name in assembly.GetManifestResourceNames())
    {
        const string marker = "Web.Static.";
        var idx = name.IndexOf(marker, StringComparison.Ordinal);
        if (idx < 0)
            continue;
        var fileName = name[(idx + marker.Length)..];
        using var stream = assembly.GetManifestResourceStream(name)!;
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        result[fileName] = ms.ToArray();
    }
    return result;
}

static ApiModel LoadModel(Options options)
{
    using var xml = new MemoryStream(options.Xml);
    using var dll = new MemoryStream(options.Dll);
    return ModelBuilder.Build(xml, dll, options.Version);
}
