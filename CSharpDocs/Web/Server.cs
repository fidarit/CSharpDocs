using System.IO.Compression;
using System.Text;
using CSharpDocs.Data;
using CSharpDocs.Storage;

namespace CSharpDocs.Web;

/// <summary>Логика сервера документации (без привязки к ASP.NET).</summary>
public sealed class DocsServer
{
    private const int PageSize = 40;
    private const int SearchResultLimit = 10;

    private readonly ApiModel _model;
    private readonly CommentStore? _store;
    public bool CommentsEnabled => _store is not null;
    private readonly Dictionary<string, byte[]> _staticFiles;
    private readonly bool _mcpReadOnly;
    private readonly string _commentAdminKey;

    // Дерево неизменно на весь запуск — храним сжатую копию.
    private readonly byte[] _treeGzip;

    public DocsServer(ApiModel model, CommentStore? store, Dictionary<string, byte[]> staticFiles, bool mcpReadOnly = false, string commentAdminKey = "")
    {
        _model = model;
        _store = store;
        _staticFiles = staticFiles;
        _mcpReadOnly = mcpReadOnly;
        _commentAdminKey = commentAdminKey;

        _treeGzip = BuildCompressedTree(model);
    }

    public DocResponse Home(bool fragment = false) => Render("", HomePage(), fragment);

    public DocResponse TypePage(string slug, bool fragment = false)
    {
        if (!_model.BySlug.TryGetValue(slug, out var t))
            return DocResponse.NotFound;
        return Render(t.Name, Pages.TypePage(t, "", _store?.ForTarget(t.Slug), !_commentAdminKey.Equals("", StringComparison.Ordinal)), fragment);
    }

    public DocResponse MemberPage(string slug, string member, bool fragment = false)
    {
        if (!_model.BySlug.TryGetValue(slug, out var t))
            return DocResponse.NotFound;
        var m = t.Members.FirstOrDefault(x => x.Slug == member)
            ?? t.Extensions.FirstOrDefault(x => x.Slug == member);
        if (m is null)
            return DocResponse.NotFound;
        return Render(t.Name + "." + m.Name, Pages.MemberPage(t, m, "", _store?.ForTarget(t.Slug + "/" + m.Slug), _model, !_commentAdminKey.Equals("", StringComparison.Ordinal)), fragment);
    }

    public DocResponse AllComments(bool fragment = false)
    {
        if (_store is null)
            return DocResponse.NotFound;

        return Render(UiLanguage.Translate("all_comments"), Pages.AllCommentsPage(_store.All(), _model, !_commentAdminKey.Equals("", StringComparison.Ordinal)), fragment);
    }

    /// <summary>JSON со всей структурой дерева типов для клиента (gzip при поддержке).</summary>
    public DocResponse ApiTree(bool acceptGzip = false) => acceptGzip
        ? new DocResponse(200, "application/json; charset=utf-8", _treeGzip) { ContentEncoding = "gzip" }
        : new DocResponse(200, "application/json; charset=utf-8", Gunzip(_treeGzip));

    /// <summary>JSON-объект «slug → число комментариев» для индикации в дереве.</summary>
    public DocResponse ApiComments()
    {
        if (_store is null)
            return DocResponse.NotFound;
        var json = ApiJson.BuildCounts(_store.Counts());
        return new DocResponse(200, "application/json; charset=utf-8", Encoding.UTF8.GetBytes(json));
    }

    public string SearchDocumentation(string query)
    {
        if (string.IsNullOrWhiteSpace(query))
            return "Please provide a search query.";

        var alternatives = ParseSearchQuery(query);
        var results = new List<SearchHit>();
        foreach (var type in _model.Types)
        {
            var typeMatch = MatchScore(alternatives, (type.Name, 1000), (type.FullName, 900), (Plain(type.Summary), 250), (Plain(type.Remarks), 150));
            if (typeMatch.Score > 0)
                results.Add(new SearchHit(typeMatch.Score, typeMatch.Priority, $"Type: {type.FullName} [{type.Slug}]\n{Plain(type.Summary)}"));

            foreach (var member in type.Members)
            {
                var memberMatch = MatchScore(alternatives,
                    (member.Name, 800),
                    (member.FullName, 700),
                    (member.Signature, 300),
                    (Plain(member.Summary), 200),
                    (Plain(member.Remarks), 120),
                    (Plain(member.Returns), 100));
                if (memberMatch.Score > 0)
                    results.Add(new SearchHit(memberMatch.Score, memberMatch.Priority,
                        $"{member.Kind}: {member.FullName} [{type.Slug}/{member.Slug}]\n{Plain(member.Summary)}\nSignature: {member.Signature}"));
            }
        }

        foreach (var comment in _store?.All() ?? [])
        {
            var commentMatch = MatchScore(alternatives, (comment.TargetTitle, 250), (comment.Body, 150), (comment.Author, 25));
            if (commentMatch.Score > 0)
                results.Add(new SearchHit(commentMatch.Score, commentMatch.Priority,
                    $"Comment: {comment.TargetTitle} [{comment.Target}]\n{comment.Author}: {Limit(comment.Body, 400)}"));
        }

        return results.Count == 0
            ? "No results found."
            : string.Join("\n\n", results
                .OrderByDescending(result => result.Priority)
                .ThenByDescending(result => result.Score)
                .ThenBy(result => result.Text, StringComparer.Ordinal)
                .Take(SearchResultLimit)
                .Select(result => result.Text));
    }

    private static SearchTerm[][] ParseSearchQuery(string query)
    {
        var alternatives = new List<List<SearchTerm>> { new() };
        var token = new StringBuilder();
        var quoted = false;

        void AddToken()
        {
            if (token.Length == 0)
                return;
            var value = token.ToString();
            token.Clear();
            alternatives[^1].Add(new SearchTerm(value, quoted));
        }

        foreach (var character in query)
        {
            if (character == '"')
            {
                AddToken();
                quoted = !quoted;
            }
            else if (!quoted && character == '|')
            {
                AddToken();
                alternatives.Add(new List<SearchTerm>());
            }
            else if (!quoted && char.IsWhiteSpace(character))
            {
                AddToken();
            }
            else
                token.Append(character);
        }
        AddToken();
        return alternatives.Where(group => group.Count > 0).Select(group => group.ToArray()).ToArray();
    }

    private static SearchMatch MatchScore(SearchTerm[][] alternatives, params (string Text, int Weight)[] fields)
    {
        var bestExactScore = 0;
        var bestPartialScore = 0;
        var bestPhraseScore = 0;
        foreach (var terms in alternatives)
        {
            var groupMatch = MatchGroup(terms, fields);
            if (groupMatch.Score == 0)
                continue;

            if (groupMatch.IsExact)
                bestExactScore = Math.Max(bestExactScore, groupMatch.Score);
            else
                bestPartialScore = Math.Max(bestPartialScore, groupMatch.Score);

            if (IsPhraseMatch(terms, fields))
                bestPhraseScore = Math.Max(bestPhraseScore, groupMatch.Score);
        }

        if (bestPhraseScore > 0)
            return new SearchMatch(bestPhraseScore, 2);
        return bestExactScore > 0
            ? new SearchMatch(bestExactScore, 1)
            : new SearchMatch(bestPartialScore, 0);
    }

    private static GroupMatch MatchGroup(SearchTerm[] terms, (string Text, int Weight)[] fields)
    {
        var score = 0;
        var exact = true;
        foreach (var term in terms)
        {
            var termMatch = MatchTerm(term, fields);
            if (termMatch.Score == 0)
                return new GroupMatch(0, false);

            score += termMatch.Score;
            exact &= termMatch.IsExact;
        }

        return new GroupMatch(score, exact);
    }

    private static TermMatch MatchTerm(SearchTerm term, (string Text, int Weight)[] fields)
    {
        var bestScore = 0;
        var exact = false;
        foreach (var (text, weight) in fields)
        {
            if (text.Length == 0)
                continue;

            var match = GetTermMatchScore(text, term);
            bestScore = Math.Max(bestScore, match == 0 ? 0 : weight + match);
            exact |= match == 300 || !term.IsPhrase && ContainsWholeTerm(text, term.Value);
        }

        return new TermMatch(bestScore, exact);
    }

    private static int GetTermMatchScore(string text, SearchTerm term)
    {
        var comparison = StringComparison.OrdinalIgnoreCase;
        if (term.IsPhrase)
            return text.Contains(term.Value, comparison) ? 300 : 0;
        if (string.Equals(text, term.Value, comparison))
            return 300;
        if (text.StartsWith(term.Value, comparison))
            return 200;
        return text.Contains(term.Value, comparison) ? 100 : 0;
    }

    private static bool IsPhraseMatch(SearchTerm[] terms, (string Text, int Weight)[] fields)
    {
        if (terms.Any(term => term.IsPhrase))
            return true;
        if (terms.Length < 2)
            return false;

        var phrase = string.Join(' ', terms.Select(term => term.Value));
        return fields.Any(field => field.Text.Contains(phrase, StringComparison.OrdinalIgnoreCase));
    }

    private static bool ContainsWholeTerm(string text, string term)
    {
        var start = 0;
        while ((start = text.IndexOf(term, start, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            var end = start + term.Length;
            var startsAtBoundary = start == 0 || !char.IsLetterOrDigit(text[start - 1]);
            var endsAtBoundary = end == text.Length || !char.IsLetterOrDigit(text[end]);
            if (startsAtBoundary && endsAtBoundary)
                return true;
            start++;
        }
        return false;
    }

    private static string Limit(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength] + "…";

    private sealed record SearchHit(int Score, int Priority, string Text);
    private sealed record SearchMatch(int Score, int Priority);
    private sealed record SearchTerm(string Value, bool IsPhrase);
    private sealed record GroupMatch(int Score, bool IsExact);
    private sealed record TermMatch(int Score, bool IsExact);

    public string GetDocumentation(string slug)
    {
        var split = slug.Split('/', 2);
        if (!_model.BySlug.TryGetValue(split[0], out var type))
            return "Documentation item not found.";

        if (split.Length == 1)
        {
            var text = new StringBuilder()
                .AppendLine($"{type.KindLabel} {type.FullName}")
                .AppendLine(type.Summary.Length > 0 ? Plain(type.Summary) : "")
                .AppendLine(type.Remarks.Length > 0 ? "Remarks: " + Plain(type.Remarks) : "");
            if (type.Parent is not null)
                text.AppendLine("Base type: " + type.Parent.FullName);
            foreach (var typeMember in type.Members.Concat(type.Extensions))
                text.AppendLine($"{typeMember.Kind}: {typeMember.Signature} — {Plain(typeMember.Summary)} [{type.Slug}/{typeMember.Slug}]");
            AppendComments(text, type.Slug);
            return text.ToString();
        }

        var member = type.Members.Concat(type.Extensions).FirstOrDefault(m => m.Slug == split[1]);
        if (member is null)
            return "Documentation item not found.";

        var result = new StringBuilder()
            .AppendLine($"{member.Kind}: {member.FullName}")
            .AppendLine("Signature: " + member.Signature)
            .AppendLine(Plain(member.Summary))
            .AppendLine(member.Remarks.Length > 0 ? "Remarks: " + Plain(member.Remarks) : "")
            .AppendLine(member.Returns.Length > 0 ? "Returns: " + Plain(member.Returns) : "");
        foreach (var param in member.ParamDocs)
            result.AppendLine($"Parameter {param.Name}: {Plain(param.Summary)}");
        AppendComments(result, type.Slug + "/" + member.Slug);
        return result.ToString();
    }

    public string GetComments(string slug)
    {
        if (_store is null)
            return "Comments are disabled.";
        if (!TryResolveTarget(slug, out var target, out _))
            return "Documentation item not found.";
        var comments = _store.ForTarget(target);
        return comments.Count == 0
            ? "There are no comments yet."
            : string.Join("\n\n", comments.Select(c => $"{c.Author} ({c.CreatedAt.ToLocalTime():yyyy-MM-dd HH:mm}):\n{c.Body}"));
    }

    public string AddMcpComment(string slug, string author, string body)
    {
        if (_store is null)
            return "Comments are disabled.";
        if (_mcpReadOnly)
            return "Adding comments is disabled because MCP is in read-only mode.";
        if (!TryResolveTarget(slug, out var target, out var title))
            return "Documentation item not found.";
        if (string.IsNullOrWhiteSpace(body))
            return "Comment cannot be empty.";
        if (body.Length > 10000 || author.Length > 200)
            return "Comment exceeds the maximum allowed length.";

        _store.Add(new Comment { Target = target, TargetTitle = title, Author = author.Trim(), Body = body.Trim() });
        return "Comment added to " + title + ".";
    }

    private bool TryResolveTarget(string slug, out string target, out string title)
    {
        target = title = "";
        var split = slug.Split('/', 2);
        if (!_model.BySlug.TryGetValue(split[0], out var type))
            return false;
        if (split.Length == 1)
        {
            target = type.Slug;
            title = type.FullName;
            return true;
        }

        var member = type.Members.Concat(type.Extensions).FirstOrDefault(m => m.Slug == split[1]);
        if (member is null)
            return false;
        target = type.Slug + "/" + member.Slug;
        title = type.FullName + "." + member.Name;
        return true;
    }

    private void AppendComments(StringBuilder text, string target)
    {
        if (_store is null)
            return;
        var comments = _store.ForTarget(target);
        if (comments.Count == 0)
            return;

        text.AppendLine("Comments:");
        foreach (var comment in comments)
            text.AppendLine($"- {comment.Author} ({comment.CreatedAt.ToLocalTime():yyyy-MM-dd HH:mm}): {comment.Body}");
    }

    private static string Plain(string html) => Data.ModelBuilder.Plain(html);

    private static byte[] BuildCompressedTree(ApiModel model)
    {
        using var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionLevel.Optimal, leaveOpen: true))
            ApiJson.WriteTree(gzip, model);
        return output.ToArray();
    }

    private static byte[] Gunzip(byte[] data)
    {
        var outputLength = BitConverter.ToUInt32(data, data.Length - sizeof(uint));
        using var input = new MemoryStream(data);
        using var gzip = new GZipStream(input, CompressionMode.Decompress);
        var output = new byte[outputLength];
        var offset = 0;
        while (offset < output.Length)
        {
            var read = gzip.Read(output, offset, output.Length - offset);
            if (read == 0)
                throw new InvalidDataException("Поврежденный gzip-кэш дерева API");
            offset += read;
        }
        return output;
    }

    public DocResponse AddComment(CommentForm form)
    {
        if (_store is null)
            return DocResponse.NotFound;
        if (!TryResolveTarget(form.Target, out var target, out var title))
            return DocResponse.NotFound;

        _store.Add(new Comment
        {
            Target = target,
            TargetTitle = title,
            Author = form.Author,
            Body = form.Body,
        });
        return DocResponse.Redirect("/type/" + target + "#comments");
    }

    public DocResponse EditComment(long id, string expectedBody, string body, string key, string returnUrl = "") =>
        ChangeComment(id, expectedBody, body, key, returnUrl, delete: false);

    public DocResponse DeleteComment(long id, string expectedBody, string key, string returnUrl = "") =>
        ChangeComment(id, expectedBody, "", key, returnUrl, delete: true);

    private DocResponse ChangeComment(long id, string expectedBody, string body, string key, string returnUrl, bool delete)
    {
        if (_store is null)
            return DocResponse.NotFound;
        if (_commentAdminKey.Length == 0 || !System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(_commentAdminKey), Encoding.UTF8.GetBytes(key)))
            return new DocResponse(403, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes(UiLanguage.Translate("comment_changes_forbidden")));
        if (!delete && string.IsNullOrWhiteSpace(body))
            return new DocResponse(400, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes(UiLanguage.Translate("comment_empty")));
        if (body.Length > 10000)
            return new DocResponse(400, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes(UiLanguage.Translate("comment_too_long")));
        var target = _store.TargetFor(id);
        if (target is null)
            return new DocResponse(404, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes(UiLanguage.Translate("comment_not_found")));
        var changed = delete ? _store.Delete(id, expectedBody) : _store.Update(id, expectedBody, body);
        if (!changed)
            return new DocResponse(409, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes(UiLanguage.Translate("comment_conflict")));
        var destination = IsLocalReturnUrl(returnUrl) ? returnUrl : "/type/" + target + "#comments";
        return DocResponse.Redirect(destination);
    }

    private static bool IsLocalReturnUrl(string url) =>
        url.StartsWith("/", StringComparison.Ordinal) &&
        !url.StartsWith("//", StringComparison.Ordinal) &&
        !url.Contains('\\') &&
        !url.Contains('\r') &&
        !url.Contains('\n');

    public DocResponse Static(string file)
    {
        if (file.Contains("..", StringComparison.Ordinal) || file.Contains('/'))
            return DocResponse.NotFound;
        return _staticFiles.TryGetValue(file, out var content)
            ? DocResponse.File(ContentType(file), content)
            : DocResponse.NotFound;
    }

    private string HomePage() => Pages.HomePage(_model, CommentsEnabled);

    private DocResponse Render(string pageTitle, string body, bool fragment)
    {
        if (fragment)
            return DocResponse.Html(body);

        var chrome = new Chrome(
            Brand: _model.Title,
            PageTitle: pageTitle,
            Source: _model.Meta.SiteName.Length > 0 ? _model.Meta.SiteName : _model.Version,
            TargetFramework: _model.Meta.TargetFramework,
            CommentsEnabled: CommentsEnabled);
        return DocResponse.Html(Layout.Page(chrome, "", body));
    }

    private static string ContentType(string file) => file switch
    {
        _ when file.EndsWith(".css", StringComparison.Ordinal) => "text/css; charset=utf-8",
        _ when file.EndsWith(".json", StringComparison.Ordinal) => "application/json; charset=utf-8",
        _ when file.EndsWith(".js", StringComparison.Ordinal) => "text/javascript; charset=utf-8",
        _ => "application/octet-stream",
    };

    /// <summary>Регистрирует маршруты в приложении ASP.NET.</summary>
    public void Map(WebApplication app)
    {
        app.MapGet("/", (HttpRequest r) => ToResult(Home(IsFragment(r))));
        app.MapGet("/type/{slug}", (HttpRequest r, string slug) => ToResult(TypePage(slug, IsFragment(r))));
        app.MapGet("/type/{slug}/{member}", (HttpRequest r, string slug, string member) => ToResult(MemberPage(slug, member, IsFragment(r))));
        app.MapGet("/api/tree", (HttpRequest r) => ToResult(ApiTree(AcceptsGzip(r))));
        app.MapGet("/static/{file}", (string file) => ToResult(Static(file)));
        if (!CommentsEnabled)
            return;
        app.MapGet("/api/comments", () => ToResult(ApiComments()));
        app.MapGet("/all", (HttpRequest r) => ToResult(AllComments(IsFragment(r))));
        app.MapPost("/comment", async (HttpRequest request) =>
        {
            var form = await request.ReadFormAsync();
            return ToResult(AddComment(new CommentForm(
                form["target"].ToString(),
                form["author"].ToString(),
                form["body"].ToString())));
        });
        app.MapPost("/comment/{id:long}/edit", async (HttpRequest request, long id) =>
        {
            var form = await request.ReadFormAsync();
            return ToResult(EditComment(id, form["expected"].ToString(), form["body"].ToString(), form["key"].ToString(), form["returnUrl"].ToString()));
        });
        app.MapPost("/comment/{id:long}/delete", async (HttpRequest request, long id) =>
        {
            var form = await request.ReadFormAsync();
            return ToResult(DeleteComment(id, form["expected"].ToString(), form["key"].ToString(), form["returnUrl"].ToString()));
        });
    }

    /// <summary>Клиент готов принять gzip.</summary>
    private static bool AcceptsGzip(HttpRequest request) =>
        request.Headers.AcceptEncoding.ToString().Contains("gzip", StringComparison.OrdinalIgnoreCase);

    /// <summary>Запрос от AJAX-навигации: нужен только фрагмент без каркаса страницы.</summary>
    private static bool IsFragment(HttpRequest request) =>
        request.Headers["X-Requested-With"] == "fetch";

    private static IResult ToResult(DocResponse response) => response.Status switch
    {
        404 => Results.NotFound(),
        303 => Results.Redirect(Encoding.UTF8.GetString(response.Body)),
        _ => Bytes(response),
    };

    private static IResult Bytes(DocResponse response)
    {
        var bytes = Results.Bytes(response.Body, response.ContentType);
        return response.ContentEncoding is null ? bytes : new EncodedResult(bytes, response.ContentEncoding);
    }

    /// <summary>Обёртка, добавляющая Content-Encoding к ответу с байтами.</summary>
    private sealed class EncodedResult(IResult inner, string encoding) : IResult
    {
        public Task ExecuteAsync(HttpContext httpContext)
        {
            httpContext.Response.Headers.ContentEncoding = encoding;
            return inner.ExecuteAsync(httpContext);
        }
    }
}
