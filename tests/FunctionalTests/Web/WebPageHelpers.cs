using System.Text.RegularExpressions;

namespace Microsoft.eShopWeb.FunctionalTests.Web;

public static class WebPageHelpers
{
    public static string TokenTag = "__RequestVerificationToken";

    public static string GetRequestVerificationToken(string input)
    {
        string regexpression = @"name=""__RequestVerificationToken"" type=""hidden"" value=""([-A-Za-z0-9+=/\\_]+?)""";
        return RegexSearch(regexpression, input);
    }

    public static string GetId(string input)
    {
        string regexpression = @"name=""Items\[0\].Id"" value=""(\d)""";
        return RegexSearch(regexpression, input);
    }

    /// <summary>
    /// Reads the hidden line id and quantity fields of a rendered checkout page, as a browser
    /// would submit them.
    /// </summary>
    public static List<KeyValuePair<string, string>> GetCheckoutLineFields(string checkoutPage)
    {
        return Regex.Matches(checkoutPage, @"<input type=""hidden"" name=""(Items\[\d+\]\.(?:Id|Quantity))"" value=""(\d+)""")
            .Select(match => new KeyValuePair<string, string>(match.Groups[1].Value, match.Groups[2].Value))
            .ToList();
    }

    private static string RegexSearch(string regexpression, string input)
    {
        var regex = new Regex(regexpression);
        var match = regex.Match(input);
        return match.Groups.Values.LastOrDefault().Value;
    }
}
