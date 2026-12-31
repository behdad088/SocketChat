using Identity.API.RateLimiting;
using Identity.API.Services.Account;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;

namespace Identity.API.Pages.Account.ForgotPassword;

[EnableRateLimiting("forgot-password")]
public class Index : PageModel
{
    private readonly IAccountService _accountService;
    private readonly LoginNameRateLimiter _loginNames;

    public Index(IAccountService accountService, LoginNameRateLimiter loginNames)
    {
        _accountService = accountService;
        _loginNames = loginNames;
    }

    [BindProperty] public InputModel Input { get; set; } = default!;
    public ViewModel View { get; set; } = default!;

    public IActionResult OnGet()
    {
        BindModel(Request.Query["returnUrl"]);

        return Page();
    }

    public async Task<IActionResult> OnPost()
    {
        if (!ModelState.IsValid)
        {
            BindModel(Input.ReturnUrl);
            return Page();
        }

        if (!_loginNames.TryTake(LoginNameScope.ForgotPassword, Input.Email))
            return StatusCode(StatusCodes.Status429TooManyRequests);

        await _accountService.ForgotPasswordAsync(Input.Email!, Input.ReturnUrl);

        BindModel(Input.ReturnUrl, Input.Email, true);
        return Page();
    }

    private void BindModel(
        string? redirectUrl = null,
        string? email = null,
        bool showMessage = false)
    {
        Input = new InputModel
        {
            ReturnUrl = redirectUrl
        };

        View = new ViewModel
        {
            Email = email,
            ShowMessage = showMessage
        };
    }
}
