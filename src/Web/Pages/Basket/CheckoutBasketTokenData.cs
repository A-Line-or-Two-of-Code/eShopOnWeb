using System.Globalization;
using Microsoft.AspNetCore.Antiforgery;

namespace Microsoft.eShopWeb.Web.Pages.Basket;

/// <summary>
/// Writes the id of the basket that the checkout page showed into the page's antiforgery token,
/// and reads it back when the form is posted. A saved copy of an earlier checkout form then
/// names the earlier basket, so the checkout page can refuse it instead of ordering the
/// buyer's current basket. The token is encrypted and signed, so a buyer cannot change the id.
/// </summary>
public sealed class CheckoutBasketTokenData : IAntiforgeryAdditionalDataProvider
{
    private static readonly object RenderedBasketKey = new();
    private static readonly object PostedBasketKey = new();

    /// <summary>Records the basket shown in this response, before its form is rendered.</summary>
    public static void SetRenderedBasket(HttpContext httpContext, int basketId) =>
        httpContext.Items[RenderedBasketKey] = basketId;

    /// <summary>
    /// The basket named by the posted antiforgery token, or null when the token names none,
    /// for example because it came from another page.
    /// </summary>
    public static int? GetPostedBasket(HttpContext httpContext) =>
        httpContext.Items.TryGetValue(PostedBasketKey, out var basketId) ? (int?)basketId : null;

    public string GetAdditionalData(HttpContext context) =>
        context.Items.TryGetValue(RenderedBasketKey, out var basketId)
            ? ((int)basketId!).ToString(CultureInfo.InvariantCulture)
            : string.Empty;

    /// <summary>
    /// Accepts every token. Tokens from other pages carry no basket, and only the checkout page
    /// knows the buyer's current basket, so it does the comparison.
    /// </summary>
    public bool ValidateAdditionalData(HttpContext context, string additionalData)
    {
        if (int.TryParse(additionalData, NumberStyles.None, CultureInfo.InvariantCulture, out var basketId))
        {
            context.Items[PostedBasketKey] = basketId;
        }
        return true;
    }
}
