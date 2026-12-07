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

    public const string CheckoutUnavailableMessage = "Checkout is not available on this site right now. Your basket has not been changed.";

    public BasketViewModel BasketModel { get; set; } = new BasketViewModel();

    public async Task OnGet()
    {
        await SetBasketModelAsync();
        CheckoutBasketTokenData.SetRenderedBasket(HttpContext, BasketModel.Id);
    }

    /// <param name="items">The basket lines and quantities shown on the checkout form.</param>
    public async Task<IActionResult> OnPost(IEnumerable<BasketItemViewModel> items)
    {
        try
        {
            await SetBasketModelAsync();

            if (!ModelState.IsValid)
            {
                return BadRequest();
            }

            // Only a form rendered for the buyer's current basket may order it. A form from an
            // earlier, finished checkout, or one not from the checkout page, goes back to review.
            var reviewedBasketId = CheckoutBasketTokenData.GetPostedBasket(HttpContext);
            if (reviewedBasketId != BasketModel.Id)
            {
                _logger.LogWarning("Ignored a checkout form for basket {PostedBasketId}; the current basket is {CurrentBasketId}.",
                    reviewedBasketId?.ToString() ?? "none", BasketModel.Id);
                return RedirectToPage("/Basket/Index");
            }

            // An empty basket has nothing to order; checking here keeps that redirect even where
            // the database refuses checkout writes.
            if (!BasketModel.Items.Any())
            {
                _logger.LogWarning("Checkout of basket {BasketId} found it empty; redirected to the basket page.", BasketModel.Id);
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
        catch (ReviewedQuantitiesChangedException)
        {
            // The basket's lines changed after the buyer reviewed them, for example in another tab.
            // Nothing from this checkout was saved; the buyer reviews the current basket again.
            _logger.LogWarning("Checkout of basket {BasketId} found lines that differ from the reviewed ones; redirected to the basket page.",
                BasketModel.Id);
            return RedirectToPage("/Basket/Index");
        }
        catch (TransactionsNotSupportedException transactionsNotSupportedException)
        {
            // Nothing was written. Show the basket again with the reason instead of an error page.
            _logger.LogWarning(transactionsNotSupportedException.Message);
            ModelState.AddModelError(string.Empty, CheckoutUnavailableMessage);
            CheckoutBasketTokenData.SetRenderedBasket(HttpContext, BasketModel.Id);
            return Page();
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
