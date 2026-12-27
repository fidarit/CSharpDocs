using System.Text;
using System.IO.Compression;
using CSharpDocs.Data;
using CSharpDocs.Storage;
using CSharpDocs.Web;

namespace CSharpDocs.Tests;

public class ServerTests
{
    private static (DocsServer Server, ApiModel Model, string DbPath) Create()
    {
        var model = TestModel.LoadOrSkip();
        var dbPath = Path.Combine(Path.GetTempPath(), $"docs-{Guid.NewGuid():N}.db");
        var store = new CommentStore(dbPath);
        return (new DocsServer(model, store, []), model, dbPath);
    }

    private static string Body(DocResponse response) => Encoding.UTF8.GetString(response.Body);

    [Fact]
    public void Comments_Can_Be_Enabled_And_Disabled_With_Arguments()
    {
        var xml = Environment.GetEnvironmentVariable("CSHARPDOCS_XML");
        if (string.IsNullOrEmpty(xml) || !File.Exists(xml))
            Assert.Skip("Сэмпл не задан: установите CSHARPDOCS_XML");

        var enabled = Options.FromArgs(["-xml", xml!, "-comments"]);
        var disabled = Options.FromArgs(["-xml", xml!, "-comments", "false"]);

        Assert.True(enabled.CommentsEnabled);
        Assert.False(disabled.CommentsEnabled);
    }

    [Fact]
    public void Disabled_Comments_Are_Unavailable()
    {
        var model = TestModel.LoadOrSkip();
        var type = model.Types.First(t => t.Members.Count > 0);
        var server = new DocsServer(model, null, []);

        Assert.False(server.CommentsEnabled);
        Assert.DoesNotContain("Все комментарии", Body(server.Home()));
        Assert.DoesNotContain("comment-form", Body(server.TypePage(type.Slug)));
        Assert.DoesNotContain("comment-form", Body(server.MemberPage(type.Slug, type.Members[0].Slug)));
        Assert.Equal(404, server.AllComments().Status);
        Assert.Equal(404, server.ApiComments().Status);
        Assert.Equal(404, server.AddComment(new CommentForm(type.Slug, "Author", "Text")).Status);
        Assert.Equal(404, server.EditComment(1, "old", "new", "key").Status);
        Assert.Equal(404, server.DeleteComment(1, "old", "key").Status);
        Assert.Equal("Comments are disabled.", server.GetComments(type.Slug));
        Assert.Equal("Comments are disabled.", server.AddMcpComment(type.Slug, "Author", "Text"));
    }

    [Fact]
    public void Home_Returns_Html()
    {
        var (server, model, db) = Create();
        try
        {
            var response = server.Home();
            Assert.Equal(200, response.Status);
            Assert.Contains(model.Title, Body(response));
            Assert.Contains("Все комментарии", Body(response));
        }
        finally { File.Delete(db); }
    }

    [Fact]
    public void Type_And_Member_Pages()
    {
        var (server, model, db) = Create();
        try
        {
            var type = model.Types.First(t => t.Parent is not null && t.Members.Count > 0);
            var typePage = server.TypePage(type.Slug);
            Assert.Equal(200, typePage.Status);
            Assert.Contains("Наследование", Body(typePage));

            var member = type.Members[0];
            var memberPage = server.MemberPage(type.Slug, member.Slug);
            Assert.Equal(200, memberPage.Status);
            Assert.Contains("signature", Body(memberPage));
        }
        finally { File.Delete(db); }
    }

    [Fact]
    public void Unknown_Returns_404()
    {
        var (server, _, db) = Create();
        try
        {
            Assert.Equal(404, server.TypePage("nonexistent").Status);
        }
        finally { File.Delete(db); }
    }

    [Fact]
    public void Member_Page_Uses_Short_Slug()
    {
        var type = new ApiType { Name = "State", FullName = "Example.State", Slug = "example-state", Kind = TypeKind.Enum };
        var member = new ApiMember
        {
            Owner = type,
            Kind = MemberKind.Field,
            Name = "Ready",
            FullName = "Example.State.Ready",
            Slug = "ready",
            Signature = "State.Ready",
        };
        type.Members.Add(member);
        var model = new ApiModel();
        model.Types.Add(type);
        model.BySlug[type.Slug] = type;
        var db = Path.Combine(Path.GetTempPath(), $"docs-{Guid.NewGuid():N}.db");
        try
        {
            using var store = new CommentStore(db);
            var server = new DocsServer(model, store, []);
            var shortPage = server.MemberPage(type.Slug, "ready");
            Assert.Equal(200, shortPage.Status);
            Assert.DoesNotContain("target_url", Body(shortPage));
            Assert.Contains("name=\"target\"", Body(shortPage));
        }
        finally { File.Delete(db); }
    }

    [Fact]
    public void Search_And_Tree()
    {
        var (server, model, db) = Create();
        try
        {
            // JSON-дерево отдаётся целиком и содержит типы и пространства имён.
            var tree = server.ApiTree();
            Assert.Equal(200, tree.Status);
            Assert.Equal("application/json; charset=utf-8", tree.ContentType);
            Assert.Contains("\"kind\":\"namespace\"", Body(tree));
            Assert.Contains(model.Types[0].Slug, Body(tree));

            // gzip-вариант: те же данные в сжатом виде.
            var gz = server.ApiTree(acceptGzip: true);
            Assert.Equal("gzip", gz.ContentEncoding);
            Assert.True(gz.Body.Length < tree.Body.Length);
            using var compressed = new MemoryStream(gz.Body);
            using var gzip = new GZipStream(compressed, CompressionMode.Decompress);
            using var plain = new MemoryStream();
            gzip.CopyTo(plain);
            Assert.Equal(tree.Body, plain.ToArray());

            // AJAX-фрагмент: без каркаса страницы (нет <html>), но с контентом типа.
            var withParent = model.Types.First(t => t.Parent is not null);
            var fragment = server.TypePage(withParent.Slug, fragment: true);
            Assert.Equal(200, fragment.Status);
            Assert.DoesNotContain("<html", Body(fragment));
            Assert.Contains("Наследование", Body(fragment));

            // Полная страница: с каркасом.
            Assert.Contains("<html", Body(server.TypePage(withParent.Slug)));
        }
        finally { File.Delete(db); }
    }

    [Fact]
    public void Comment_Flow()
    {
        var (server, model, db) = Create();
        try
        {
            var type = model.Types[0];
            var redirect = server.AddComment(new CommentForm(type.Slug, "Иван", "Проверка"));
            Assert.Equal(303, redirect.Status);
            Assert.Equal("/type/" + type.Slug + "#comments", Body(redirect));
            Assert.Contains("Проверка", Body(server.TypePage(type.Slug)));
            Assert.Contains("Иван", Body(server.AllComments()));
        }
        finally { File.Delete(db); }
    }

    [Fact]
    public void Comment_Changes_Require_Key_And_Reject_Stale_Forms()
    {
        var model = TestModel.LoadOrSkip();
        var db = Path.Combine(Path.GetTempPath(), $"docs-{Guid.NewGuid():N}.db");
        using var store = new CommentStore(db);
        var server = new DocsServer(model, store, [], commentAdminKey: "known-key");
        try
        {
            var type = model.Types[0];
            server.AddComment(new CommentForm(type.Slug, "Иван", "Исходный текст"));
            var comment = store.All().Single();
            Assert.Equal(403, server.EditComment(comment.Id, comment.Body, "Подмена", "wrong").Status);
            var editRedirect = server.EditComment(comment.Id, comment.Body, "Изменено", "known-key", "/all");
            Assert.Equal(303, editRedirect.Status);
            Assert.Equal("/all", Body(editRedirect));
            Assert.Equal(409, server.EditComment(comment.Id, comment.Body, "Старое изменение", "known-key").Status);
            comment = store.All().Single();
            Assert.Contains("Изменено", Body(server.TypePage(type.Slug)));
            var deleteRedirect = server.DeleteComment(comment.Id, comment.Body, "known-key", "https://example.com");
            Assert.Equal(303, deleteRedirect.Status);
            Assert.Equal("/type/" + type.Slug + "#comments", Body(deleteRedirect));
            Assert.Empty(store.All());
        }
        finally { File.Delete(db); }
    }

    [Fact]
    public void Comment_Changes_Are_Disabled_Without_Configured_Key()
    {
        var model = TestModel.LoadOrSkip();
        var db = Path.Combine(Path.GetTempPath(), $"docs-{Guid.NewGuid():N}.db");
        using var store = new CommentStore(db);
        var server = new DocsServer(model, store, []);
        try
        {
            server.AddComment(new CommentForm(model.Types[0].Slug, "Иван", "Не менять"));
            var comment = store.All().Single();
            Assert.Equal(403, server.DeleteComment(comment.Id, comment.Body, "anything").Status);
            Assert.Single(store.All());
        }
        finally { File.Delete(db); }
    }

    [Fact]
    public void Mcp_Reads_Documentation_And_Comments()
    {
        var (server, model, db) = Create();
        try
        {
            var type = model.Types[0];
            var documentation = server.GetDocumentation(type.Slug);
            Assert.Contains(type.FullName, documentation);
            Assert.DoesNotContain("Comments:", documentation);
            Assert.Equal("There are no comments yet.", server.GetComments(type.Slug));
            Assert.Equal("Please provide a search query.", server.SearchDocumentation(" "));
            Assert.Equal("No results found.", server.SearchDocumentation("no-such-api-symbol-9f28c1"));
            Assert.Equal("Documentation item not found.", server.GetDocumentation("missing"));
            Assert.Equal("Documentation item not found.", server.GetComments("missing"));

            Assert.Equal("Comment cannot be empty.", server.AddMcpComment(type.Slug, "Bot", " "));
            Assert.Equal("Comment exceeds the maximum allowed length.",
                server.AddMcpComment(type.Slug, "Bot", new string('x', 10001)));
            var added = server.AddMcpComment(type.Slug, "Бот", "Комментарий MCP");
            Assert.StartsWith("Comment added to ", added);
            documentation = server.GetDocumentation(type.Slug);
            Assert.Contains(type.FullName, documentation);
            Assert.Contains("Комментарий MCP", server.GetComments(type.Slug));
            Assert.Contains("Comments:", documentation);
            Assert.Contains("Комментарий MCP", documentation);
            var search = server.SearchDocumentation(type.Name);
            Assert.StartsWith($"Type: {type.FullName} [{type.Slug}]", search);
            Assert.True(search.Split("\n\n", StringSplitOptions.RemoveEmptyEntries).Length <= 10);
            Assert.Contains("Комментарий MCP", server.SearchDocumentation("Комментарий MCP"));
            Assert.Equal("Documentation item not found.", server.AddMcpComment("missing", "Bot", "Text"));
        }
        finally { File.Delete(db); }
    }

    [Fact]
    public void Mcp_Search_Does_Not_Duplicate_Extension_Methods()
    {
        var (server, model, db) = Create();
        try
        {
            var extension = model.Types.SelectMany(type => type.Extensions).FirstOrDefault();
            if (extension is null)
                Assert.Skip("в сэмпле нет методов-расширений");

            var result = server.SearchDocumentation(extension.Name);
            var slug = $"[{extension.Owner.Slug}/{extension.Slug}]";
            Assert.Equal(1, result.Split(slug, StringSplitOptions.None).Length - 1);
        }
        finally { File.Delete(db); }
    }

    [Fact]
    public void Search_Supports_Spaces_Or_Pipe_And_Phrases()
    {
        var alpha = new ApiType
        {
            Name = "Alpha",
            FullName = "Example.Alpha",
            Slug = "alpha",
            Summary = "Red",
            Remarks = "details",
        };
        var beta = new ApiType
        {
            Name = "Beta",
            FullName = "Example.Beta",
            Slug = "beta",
            Summary = "Blue details",
        };
        var model = new ApiModel();
        model.Types.AddRange([alpha, beta]);
        var db = Path.Combine(Path.GetTempPath(), $"docs-{Guid.NewGuid():N}.db");
        try
        {
            using var store = new CommentStore(db);
            var server = new DocsServer(model, store, []);

            var and = server.SearchDocumentation("Alpha Red");
            Assert.Contains("[alpha]", and);
            Assert.DoesNotContain("[beta]", and);

            var or = server.SearchDocumentation("Alpha | Beta");
            Assert.Contains("[alpha]", or);
            Assert.Contains("[beta]", or);

            var compactOr = server.SearchDocumentation("Alpha|Beta");
            Assert.Contains("[alpha]", compactOr);
            Assert.Contains("[beta]", compactOr);

            var phrase = server.SearchDocumentation("\"Red details\"");
            Assert.DoesNotContain("[alpha]", phrase);
            Assert.DoesNotContain("[beta]", phrase);

            var matchingPhrase = server.SearchDocumentation("\"Blue details\"");
            Assert.Contains("[beta]", matchingPhrase);
            Assert.DoesNotContain("[alpha]", matchingPhrase);

            var treeType = ApiTree.Build(model).Single(node => node.Slug == "alpha");
            Assert.Equal(["Red", "details"], treeType.SearchFields);
            Assert.Contains("\"searchFields\":[\"Red\",\"details\"]", Body(server.ApiTree()));

            Assert.Equal("No results found.", server.SearchDocumentation("Alpha ИЛИ Beta"));
        }
        finally { File.Delete(db); }
    }

    [Fact]
    public void Search_Ranks_Exact_Matches_First_For_And_And_Or()
    {
        var exact = new ApiType { Name = "Alpha", FullName = "Alpha", Slug = "exact", Summary = "Beta" };
        var partial = new ApiType { Name = "AlphaBetaExtra", FullName = "AlphaBetaExtra", Slug = "partial" };
        var model = new ApiModel();
        model.Types.AddRange([partial, exact]);
        var db = Path.Combine(Path.GetTempPath(), $"docs-{Guid.NewGuid():N}.db");
        try
        {
            using var store = new CommentStore(db);
            var server = new DocsServer(model, store, []);

            foreach (var query in new[] { "Alpha Beta", "Alpha|Beta" })
            {
                var results = server.SearchDocumentation(query);
                Assert.True(results.IndexOf("[exact]", StringComparison.Ordinal) <
                    results.IndexOf("[partial]", StringComparison.Ordinal));
            }
        }
        finally { File.Delete(db); }
    }

    [Fact]
    public void Search_Ranks_Exact_Description_Phrase_Above_Partial_Names()
    {
        var partialType = new ApiType { Name = "ЗакрытьДокументMode", FullName = "ЗакрытьДокументMode", Slug = "partial" };
        var serviceType = new ApiType { Name = "DocumentService", FullName = "DocumentService", Slug = "service" };
        var closeMember = new ApiMember
        {
            Kind = MemberKind.Method,
            Name = "Close",
            FullName = "DocumentService.Close",
            Slug = "close",
            Summary = "Закрыть документ",
            Owner = serviceType,
        };
        serviceType.Members.Add(closeMember);
        var model = new ApiModel();
        model.Types.AddRange([partialType, serviceType]);
        var db = Path.Combine(Path.GetTempPath(), $"docs-{Guid.NewGuid():N}.db");
        try
        {
            using var store = new CommentStore(db);
            var server = new DocsServer(model, store, []);

            foreach (var query in new[] { "Закрыть документ", "Закрыть|документ" })
            {
                var results = server.SearchDocumentation(query);
                Assert.True(results.IndexOf("DocumentService/close", StringComparison.Ordinal) <
                    results.IndexOf("[partial]", StringComparison.Ordinal));
            }
        }
        finally { File.Delete(db); }
    }

    [Fact]
    public void Search_Quoted_Phrase_With_Another_Term_Stays_Contiguous()
    {
        var type = new ApiType { Name = "DocumentApi", FullName = "DocumentApi", Slug = "api" };
        var split = new ApiMember
        {
            Kind = MemberKind.Method,
            Name = "Split",
            FullName = "DocumentApi.Split",
            Slug = "split",
            Signature = "API",
            Summary = "read",
            Remarks = "data",
            Owner = type,
        };
        var contiguous = new ApiMember
        {
            Kind = MemberKind.Method,
            Name = "Contiguous",
            FullName = "DocumentApi.Contiguous",
            Slug = "contiguous",
            Signature = "API",
            Summary = "read data",
            Owner = type,
        };
        type.Members.AddRange([split, contiguous]);
        var model = new ApiModel();
        model.Types.Add(type);
        var db = Path.Combine(Path.GetTempPath(), $"docs-{Guid.NewGuid():N}.db");
        try
        {
            using var store = new CommentStore(db);
            var server = new DocsServer(model, store, []);
            var results = server.SearchDocumentation("\"read data\" API");

            Assert.Contains("[api/contiguous]", results);
            Assert.DoesNotContain("[api/split]", results);
        }
        finally { File.Delete(db); }
    }

    [Fact]
    public void Mcp_Read_Only_Rejects_Comment_Writes()
    {
        var model = TestModel.LoadOrSkip();
        var db = Path.Combine(Path.GetTempPath(), $"docs-{Guid.NewGuid():N}.db");
        using var store = new CommentStore(db);
        var server = new DocsServer(model, store, [], mcpReadOnly: true);
        try
        {
            var type = model.Types[0];
            Assert.Equal("Adding comments is disabled because MCP is in read-only mode.",
                server.AddMcpComment(type.Slug, "Bot", "Text"));
            Assert.Empty(store.All());
        }
        finally { File.Delete(db); }
    }

    [Fact]
    public void Static_Serves_Style()
    {
        var model = TestModel.LoadOrSkip();
        var dbPath = Path.Combine(Path.GetTempPath(), $"docs-{Guid.NewGuid():N}.db");
        using var store = new CommentStore(dbPath);
        var server = new DocsServer(model, store, new Dictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["style.css"] = [1, 2, 3],
        });
        try
        {
            var response = server.Static("style.css");
            Assert.Equal(200, response.Status);
            Assert.Equal("text/css; charset=utf-8", response.ContentType);
            Assert.Equal(404, server.Static("../secret").Status);
        }
        finally { File.Delete(dbPath); }
    }
}
