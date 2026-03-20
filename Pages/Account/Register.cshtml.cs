using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using System.ComponentModel.DataAnnotations;
using TestGemini.Data;

namespace TestGemini.Pages.Account;

public sealed class RegisterModel(UserManager<ApplicationUser> userManager) : PageModel
{
    [BindProperty] public InputModel Input { get; set; } = new();
    public List<string> Errors { get; set; } = [];
    public bool Success { get; set; }

    public void OnGet() { }

    public async Task<IActionResult> OnPostAsync()
    {
        if (!ModelState.IsValid)
        {
            Errors = ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage).ToList();
            return Page();
        }

        if (Input.Password != Input.ConfirmPassword)
        {
            Errors.Add("Le password non coincidono.");
            return Page();
        }

        var user = new ApplicationUser
        {
            UserName = Input.Email,
            Email = Input.Email,
            DisplayName = Input.DisplayName,
            IsEnabled = false,
            EmailConfirmed = true
        };

        var result = await userManager.CreateAsync(user, Input.Password);
        if (result.Succeeded)
        {
            Success = true;
            return Page();
        }

        Errors = result.Errors.Select(e => e.Description).ToList();
        return Page();
    }

    public sealed class InputModel
    {
        [Required, MaxLength(100)] public string DisplayName { get; set; } = "";
        [Required, EmailAddress] public string Email { get; set; } = "";
        [Required, MinLength(8), DataType(DataType.Password)] public string Password { get; set; } = "";
        [Required, DataType(DataType.Password)] public string ConfirmPassword { get; set; } = "";
    }
}
