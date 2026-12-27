using CSharpDocs.Data;
using CSharpDocs.Storage;

using static CSharpDocs.Web.Html;

namespace CSharpDocs.Web;

/// <summary>Рендеринг HTML-страниц документации.</summary>
public static class Pages
{
    public static string HomePage(ApiModel model, bool commentsEnabled = true)
    {
        var meta = model.Meta;
        var packageRows = meta.HasPackage
            ? $"""
                <dt>{Esc(UiLanguage.Translate("package"))}</dt><dd>{Esc(meta.PackageId)}{(meta.PackageVersion.Length > 0 ? " " + Esc(meta.PackageVersion) : "")}</dd>
                {(meta.Authors.Length > 0 ? $"<dt>{Esc(UiLanguage.Translate("authors"))}</dt><dd>{Esc(meta.Authors)}</dd>" : "")}
                {(meta.PackageDescription.Length > 0 ? $"<dt>{Esc(UiLanguage.Translate("description"))}</dt><dd>{Esc(meta.PackageDescription)}</dd>" : "")}
              """
            : "";
        var tfm = meta.TargetFramework.Length > 0 ? $"<dt>{Esc(UiLanguage.Translate("framework"))}</dt><dd>{Esc(meta.TargetFramework)}</dd>" : "";

        return $"""
            <h1>{Esc(model.Title)}</h1>
            <p class="muted">{Esc(UiLanguage.Translate("home_hint"))}</p>
            <h2>{Esc(UiLanguage.Translate("assembly"))}</h2>
            <div class="dl">
              {(meta.AssemblyName.Length > 0 ? $"<dt>{Esc(UiLanguage.Translate("assembly"))}</dt><dd>{Esc(meta.AssemblyName)}</dd>" : "")}
              {(meta.AssemblyVersion.Length > 0 ? $"<dt>{Esc(UiLanguage.Translate("assembly_version"))}</dt><dd>{Esc(meta.AssemblyVersion)}</dd>" : "")}
              {tfm}
              <dt>{Esc(UiLanguage.Translate("types_count"))}</dt><dd>{model.Types.Count}</dd>
              <dt>{Esc(UiLanguage.Translate("members_count"))}</dt><dd>{model.Types.Sum(t => t.Members.Count)}</dd>
              <dt>{Esc(UiLanguage.Translate("xml_size"))}</dt><dd>{FormatSize(meta.XmlSize)}</dd>
              <dt>{Esc(UiLanguage.Translate("dll_size"))}</dt><dd>{FormatSize(meta.DllSize)}</dd>
            </div>
            {(meta.HasPackage ? $"<h2>{Esc(UiLanguage.Translate("package"))}</h2><div class=\"dl\">{packageRows}</div>" : "")}
            {(commentsEnabled ? $"<p class=\"muted\">{Link("/all", UiLanguage.Translate("all_comments"))}</p>" : "")}
            """;
    }

    private static string FormatSize(long bytes) => bytes switch
    {
        >= 1024 * 1024 => $"{bytes / 1024.0 / 1024.0:0.##} MB",
        >= 1024 => $"{bytes / 1024.0:0.#} KB",
        _ => $"{bytes} B",
    };

    public static string TypePage(ApiType type, string author, IReadOnlyList<Comment>? comments, bool canManage = false)
    {
        var kindBadge = $"""<span class="kindbadge">{Esc(type.KindLabel)}</span>""";
        var inheritance = type.Parent is null
            ? ""
            : $"""<h2>{Esc(UiLanguage.Translate("inheritance"))}</h2><div class="signature">class {Esc(type.Name)} : {Link("/type/" + type.Parent.Slug, type.Parent.Name)}</div>""";
        var summary = Wrap("summary", type.Summary);
        var remarks = WrapSection(UiLanguage.Translate("remarks"), type.Remarks);
        var children = ChildrenSection(type);
        var commentsHtml = comments is null ? "" : Comments(type.Slug, author, comments, canManage);

        return $"""
            {Breadcrumbs(type)}
            <h1>{Esc(type.Name)} {kindBadge}</h1>
            <div class="muted monospace">{Esc(type.FullName)}</div>
            {summary}
            {inheritance}
            {remarks}
            {MemberTable(UiLanguage.Translate("constructors"), type.Members.Where(m => m.IsConstructor))}
            {MemberTable(UiLanguage.Translate("values"), type.Members.Where(m => m.Kind == MemberKind.Field))}
            {MemberTable(UiLanguage.Translate("properties"), type.Members.Where(m => m.Kind == MemberKind.Property))}
            {MemberTable(UiLanguage.Translate("methods"), type.Members.Where(m => m.Kind == MemberKind.Method && !m.IsConstructor))}
            {MemberTable(UiLanguage.Translate("events"), type.Members.Where(m => m.Kind == MemberKind.Event))}
            {MemberTable(UiLanguage.Translate("extension_methods"), type.Extensions)}
            {children}
            {commentsHtml}
            """;
    }

    public static string MemberPage(ApiType owner, ApiMember member, string author, IReadOnlyList<Comment>? comments, ApiModel? model = null, bool canManage = false)
    {
        var kindBadge = $"""<span class="kindbadge">{Esc(KindLabel(member))}</span>""";
        var crumbs = $"""<div class="crumbs">{Link("/type/" + owner.Slug, owner.Name)} / <span>{Esc(member.Name)}</span></div>""";
        var summary = Wrap("summary", member.Summary);
        var returns = WrapSection(UiLanguage.Translate("return_value"), member.Returns);
        var remarks = WrapSection(UiLanguage.Translate("remarks"), member.Remarks);
        var commentsHtml = comments is null ? "" : Comments(owner.Slug + "/" + member.Slug, author, comments, canManage);

        return $"""
            {crumbs}
            <h1>{Esc(member.Name)} {kindBadge}</h1>
            <div class="signature">{(model is null ? Highlight(member.Signature) : Highlight(member.Signature, model))}</div>
            {summary}
            {DescriptionList(UiLanguage.Translate("parameters"), member.ParamDocs.Select(p => (p.Name, p.Summary)))}
            {returns}
            {DescriptionList(UiLanguage.Translate("exceptions"), member.Exceptions.Select(e => (e.Cref, e.Summary)))}
            {remarks}
            {commentsHtml}
            """;
    }

    public static string AllCommentsPage(IReadOnlyList<Comment> list, ApiModel model, bool canManage = false)
    {
        var body = list.Count == 0
            ? $"<p>{Esc(UiLanguage.Translate("no_comments"))}</p>"
            : string.Concat(list.Select(comment => CommentBlockWithTarget(comment, model, canManage)));

        return $"""
            <h1>{Esc(UiLanguage.Translate("all_comments"))}</h1>
            <p class="muted">{Esc(UiLanguage.Translate("total"))}: {list.Count}</p>
            <div class="allcomments">{body}</div>
            """;
    }

    // --- Части страниц ---

    private static string Comments(string target, string author, IReadOnlyList<Comment> list, bool canManage = false)
    {
        var body = list.Count == 0
            ? $"""<p class="muted">{Esc(UiLanguage.Translate("no_comments_yet"))}</p>"""
            : string.Concat(list.Select(comment => CommentBlock(comment, canManage)));

        return $"""
            <div class="comments" id="comments">
            <h2>{Esc(UiLanguage.Translate("comments"))}</h2>
            {body}
            <form class="comment-form" method="post" action="/comment">
              <input type="hidden" name="target" value="{Esc(target)}">
              <input type="text" name="author" placeholder="{Esc(UiLanguage.Translate("your_name"))}" value="{Esc(author)}" required>
              <textarea name="body" rows="4" placeholder="{Esc(UiLanguage.Translate("comment_placeholder"))}" required></textarea>
              <button type="submit">{Esc(UiLanguage.Translate("send"))}</button>
            </form>
            </div>
            """;
    }

    private static string CommentBlock(Comment comment, bool canManage = false) => $"""
        <div class="comment">
          <div class="meta">{Esc(comment.Author)} · {Esc(comment.CreatedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm"))}</div>
          <div class="body md">{Markdown.ToHtml(comment.Body)}</div>
          {(canManage ? CommentControls(comment) : "")}
        </div>
        """;

    private static string CommentControls(Comment comment) => $"""
        <div class="comment-manage">
          <button type="button" class="comment-edit-toggle" data-id="{comment.Id}" data-body="{Esc(comment.Body)}" aria-label="{Esc(UiLanguage.Translate("edit_comment"))}" title="{Esc(UiLanguage.Translate("edit"))}">✎</button>
          <form method="post" action="/comment/{comment.Id}/delete">
            <input type="hidden" name="expected" value="{Esc(comment.Body)}">
            <input type="hidden" name="key">
            <input type="hidden" name="returnUrl">
            <button type="submit" class="comment-delete" aria-label="{Esc(UiLanguage.Translate("delete"))}" title="{Esc(UiLanguage.Translate("delete"))}" data-confirm="{Esc(UiLanguage.Translate("confirm_delete"))}" onclick="return confirm(this.dataset.confirm)">×</button>
          </form>
        </div>
        """;

    /// <summary>Блок комментария со ссылкой на страницу, к которой он оставлен.</summary>
    private static string CommentBlockWithTarget(Comment comment, ApiModel model, bool canManage = false)
    {
        var target = comment.Target.Split('/', 2);
        if (!model.BySlug.TryGetValue(target[0], out var type))
            return CommentBlock(comment, canManage);

        var targetUrl = "/type/" + type.Slug;
        var targetTitle = type.FullName;
        if (target.Length == 2)
        {
            var member = type.Members.Concat(type.Extensions).FirstOrDefault(item => item.Slug == target[1]);
            if (member is null)
                return CommentBlock(comment, canManage);
            targetUrl += "/" + member.Slug;
            targetTitle += "." + member.Name;
        }

        return $"""
            <div class="comment">
              <div class="meta">{Esc(comment.Author)} · {Esc(comment.CreatedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm"))} · {Link(targetUrl, targetTitle)}</div>
              <div class="body md">{Markdown.ToHtml(comment.Body)}</div>
              {(canManage ? CommentControls(comment) : "")}
            </div>
            """;
    }

    private static string Breadcrumbs(ApiType type)
    {
        var chain = new List<ApiType>();
        for (var current = type; current is not null; current = current.Parent)
            chain.Add(current);
        chain.Reverse();

        var links = string.Concat(chain.Select(crumb => Link("/type/" + crumb.Slug, crumb.Name) + " / "));
        return $"""<div class="crumbs">{links}<span>{Esc(type.Name)}</span></div>""";
    }

    private static string MemberTable(string title, IEnumerable<ApiMember> members)
    {
        var list = members.ToList();
        if (list.Count == 0)
            return "";

        var rows = string.Concat(list.Select(member => $"""
            <tr>
              <td class="name">{Link($"/type/{member.Owner.Slug}/{member.Slug}", member.Display())}</td>
              <td class="desc">{Esc(ModelBuilder.Plain(member.Summary))}</td>
            </tr>
            """));

        return $"""<h2>{Esc(title)}</h2><table class="members">{rows}</table>""";
    }

    private static string DescriptionList(string title, IEnumerable<(string Name, string Summary)> items)
    {
        var list = items.ToList();
        if (list.Count == 0)
            return "";

        var rows = string.Concat(list.Select(item =>
            $"""<dt><code>{Esc(item.Name)}</code></dt><dd>{item.Summary}</dd>"""));

        return $"""<h2>{Esc(title)}</h2><div class="dl">{rows}</div>""";
    }

    private static string ChildrenSection(ApiType type)
    {
        if (type.Children.Count == 0)
            return "";

        var rows = string.Concat(type.Children.Select(child => $"""
            <tr>
              <td class="name">{Link("/type/" + child.Slug, child.Name)}</td>
              <td class="desc">{Esc(ModelBuilder.Plain(child.Summary))}</td>
            </tr>
            """));

        return $"""<h2>{Esc(UiLanguage.Translate("derived_types"))}</h2><table class="members">{rows}</table>""";
    }

    /// <summary>Оборачивает непустой HTML в div с классом.</summary>
    private static string Wrap(string cssClass, string content) =>
        content.Length > 0 ? $"""<div class="{cssClass}">{content}</div>""" : "";

    /// <summary>Секция с заголовком из непустого HTML.</summary>
    private static string WrapSection(string heading, string content) =>
        content.Length > 0 ? $"""<h2>{Esc(heading)}</h2>{content}""" : "";

    private static string KindLabel(ApiMember member) => member.Kind switch
    {
        MemberKind.Method => member.IsExtension ? "extension" : "method",
        MemberKind.Property => "property",
        MemberKind.Field => "field",
        MemberKind.Event => "event",
        _ => "member",
    };
}
