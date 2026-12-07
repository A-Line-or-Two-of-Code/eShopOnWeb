using Ardalis.GuardClauses;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.eShopWeb.ApplicationCore.Entities.OrderAggregate;
using Microsoft.eShopWeb.ApplicationCore.Exceptions;
using Microsoft.eShopWeb.ApplicationCore.Interfaces;
using Microsoft.eShopWeb.Infrastructure.Identity;
using Microsoft.eShopWeb.Web.Interfaces;

namespace Microsoft.eShopWeb.Web.Pages.Basket;

[Authorize]
public class CheckoutModel : PageModel
{
    private readonly SignInManager<ApplicationUser> _signInManager;
    private readonly ICheckoutService _checkoutService;
    private string? _username = null;
    private readonly IBasketViewModelService _basketViewModelService;
    private readonly IAppLogger<CheckoutModel> _logger;

    public CheckoutModel(IBasketViewModelService basketViewModelService,
        SignInManager<ApplicationUser> signInManager,
        ICheckoutService checkoutService,
        IAppLogger<CheckoutModel> logger)
    {
        _signInManager = signInManager;
        _checkoutService = checkoutService;
        _basketViewModelService = basketViewModelService;
        _logger = logger;
    }

    public BasketViewModel BasketModel { get; set; } = new BasketViewModel();

    public async Task OnGet()
    {
        await SetBasketModelAsync();
    }

    /// <param name="items">The basket lines and quantities shown on the checkout form.</param>
    /// <param name="basketId">
    /// The basket the checkout form was rendered for. It is only compared with the buyer's
    /// current basket, never used to choose a basket. Posts without it keep the old behaviour.
    /// </param>
    public async Task<IActionResult> OnPost(IEnumerable<BasketItemViewModel> items, int? basketId)
    {
        try
        {
            await SetBasketModelAsync();

            if (!ModelState.IsValid)
            {
                return BadRequest();
            }

            // A form from an earlier, finished checkout must not order the buyer's next basket.
            if (basketId.HasValue && basketId.Value != BasketModel.Id)
            {
                _logger.LogWarning("Ignored a checkout form for basket {PostedBasketId}; the current basket is {CurrentBasketId}.",
                    basketId.Value, BasketModel.Id);
                return RedirectToPage("/Basket/Index");
            }

            var updateModel = items.ToDictionary(b => b.Id.ToString(), b => b.Quantity);
            await _checkoutService.CheckoutAsync(BasketModel.Id,
                updateModel,
                new Address("123 Main St.", "Kent", "OH", "United States", "44240"),
                HttpContext.RequestAborted);
        }
        catch (EmptyBasketOnCheckoutException emptyBasketOnCheckoutException)
        {
            //Redirect to Empty Basket page
            _logger.LogWarning(emptyBasketOnCheckoutException.Message);
            return RedirectToPage("/Basket/Index");
        }
        catch (BasketNotFoundException basketNotFoundException)
        {
            // The basket is gone, or another request changed or removed it or one of its lines
            // while this checkout ran; nothing from this checkout was saved.
            _logger.LogWarning("Checkout of basket {BasketId} found the basket missing or changed by another request; redirected to the basket page. {Reason}",
                BasketModel.Id, basketNotFoundException.Message);
            return RedirectToPage("/Basket/Index");
        }

        return RedirectToPage("Success");
    }

    private async Task SetBasketModelAsync()
    {
        Guard.Against.Null(User?.Identity?.Name, nameof(User.Identity.Name));
        if (_signInManager.IsSignedIn(HttpContext.User))
        {
            BasketModel = await _basketViewModelService.GetOrCreateBasketForUser(User.Identity.Name);
        }
        else
        {
            GetOrSetBasketCookieAndUserName();
            BasketModel = await _basketViewModelService.GetOrCreateBasketForUser(_username!);
        }
    }

    private void GetOrSetBasketCookieAndUserName()
    {
        if (Request.Cookies.ContainsKey(Constants.BASKET_COOKIENAME))
        {
            _username = Request.Cookies[Constants.BASKET_COOKIENAME];
        }
        if (_username != null) return;

        _username = Guid.NewGuid().ToString();
        var cookieOptions = new CookieOptions();
        cookieOptions.Expires = DateTime.Today.AddYears(10);
        Response.Cookies.Append(Constants.BASKET_COOKIENAME, _username, cookieOptions);
    }
}
