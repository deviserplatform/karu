using System.Net;
using System.Text;
using Karu.Metamodel.Infra;

namespace Karu.DevIdentityServer;

/// <summary>The sign-in page (design D11): the dev users as submit buttons of one form, no password field. Every value is HTML-encoded.</summary>
public static class SignInPage
{
    public const string UserField = "karu_user";

    public static string Render(string action, IReadOnlyList<DevUserDef> users,
        IEnumerable<KeyValuePair<string, string>> authorizationParameters, string? error = null)
    {
        static string E(string s) => WebUtility.HtmlEncode(s);
        var html = new StringBuilder();
        html.Append("<!doctype html>\n<html lang=\"en\">\n<head><meta charset=\"utf-8\"><title>Karu development sign-in</title></head>\n<body>\n");
        html.Append("<h1>Karu development sign-in</h1>\n");
        if (error is not null) html.Append("<p class=\"error\" role=\"alert\">").Append(E(error)).Append("</p>\n");
        html.Append("<form method=\"post\" action=\"").Append(E(action)).Append("\">\n");
        foreach (var (name, value) in authorizationParameters)
            html.Append("<input type=\"hidden\" name=\"").Append(E(name)).Append("\" value=\"").Append(E(value)).Append("\">\n");
        html.Append("<ul>\n");
        foreach (var user in users)
        {
            html.Append("<li><button type=\"submit\" name=\"").Append(UserField).Append("\" value=\"").Append(E(user.Name)).Append("\">")
                .Append(E(user.Name)).Append("</button> <span class=\"roles\">").Append(E(string.Join(", ", user.Roles)))
                .Append("</span></li>\n");
        }
        html.Append("</ul>\n</form>\n</body>\n</html>\n");
        return html.ToString();
    }
}
