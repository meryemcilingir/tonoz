namespace HospitalityOS.Modules.Identity.Features.Common;

/// <summary>Passwords chosen in the app (invitation, reset): at least 10 characters, the login's maximum length.</summary>
internal static class PasswordRules
{
    public const int MinLength = 10;

    public const int MaxLength = Login.Login.PasswordMaxLength;
}
