using FamilyVaultApi.Resources;
using Microsoft.AspNetCore.Identity;

namespace FamilyVaultApi.Common
{
    public class LocalizedIdentityErrorDescriber : IdentityErrorDescriber
    {
        public override IdentityError PasswordMismatch()
            => new() { Code = nameof(PasswordMismatch), Description = Messages.CurrentPasswordIncorrect };

        public override IdentityError InvalidToken()
            => new() { Code = nameof(InvalidToken), Description = Messages.InvalidOrExpiredCode };

        public override IdentityError PasswordTooShort(int length)
            => new() { Code = nameof(PasswordTooShort), Description = Messages.IdentityPasswordTooShort(length) };

        public override IdentityError PasswordRequiresDigit()
            => new() { Code = nameof(PasswordRequiresDigit), Description = Messages.IdentityPasswordRequiresDigit };

        public override IdentityError PasswordRequiresLower()
            => new() { Code = nameof(PasswordRequiresLower), Description = Messages.IdentityPasswordRequiresLower };

        public override IdentityError PasswordRequiresUpper()
            => new() { Code = nameof(PasswordRequiresUpper), Description = Messages.IdentityPasswordRequiresUpper };

        public override IdentityError PasswordRequiresNonAlphanumeric()
            => new() { Code = nameof(PasswordRequiresNonAlphanumeric), Description = Messages.IdentityPasswordRequiresNonAlphanumeric };

        public override IdentityError PasswordRequiresUniqueChars(int uniqueChars)
            => new() { Code = nameof(PasswordRequiresUniqueChars), Description = Messages.IdentityPasswordRequiresUniqueChars(uniqueChars) };

        public override IdentityError DefaultError()
            => new() { Code = nameof(DefaultError), Description = Messages.IdentityDefaultError };

        public override IdentityError ConcurrencyFailure()
            => new() { Code = nameof(ConcurrencyFailure), Description = Messages.IdentityConcurrencyFailure };

        public override IdentityError DuplicateUserName(string userName)
            => new() { Code = nameof(DuplicateUserName), Description = Messages.IdentityDuplicateUserName(userName) };

        public override IdentityError InvalidUserName(string? userName)
            => new() { Code = nameof(InvalidUserName), Description = Messages.IdentityInvalidUserName(userName) };

        public override IdentityError DuplicateEmail(string email)
            => new() { Code = nameof(DuplicateEmail), Description = Messages.IdentityDuplicateEmail(email) };

        public override IdentityError InvalidEmail(string? email)
            => new() { Code = nameof(InvalidEmail), Description = Messages.IdentityInvalidEmail(email) };

        public override IdentityError DuplicateRoleName(string role)
            => new() { Code = nameof(DuplicateRoleName), Description = Messages.IdentityDuplicateRoleName(role) };

        public override IdentityError InvalidRoleName(string? role)
            => new() { Code = nameof(InvalidRoleName), Description = Messages.IdentityInvalidRoleName(role) };

        public override IdentityError UserAlreadyInRole(string role)
            => new() { Code = nameof(UserAlreadyInRole), Description = Messages.IdentityUserAlreadyInRole(role) };

        public override IdentityError UserNotInRole(string role)
            => new() { Code = nameof(UserNotInRole), Description = Messages.IdentityUserNotInRole(role) };

        public override IdentityError UserAlreadyHasPassword()
            => new() { Code = nameof(UserAlreadyHasPassword), Description = Messages.IdentityUserAlreadyHasPassword };

        public override IdentityError UserLockoutNotEnabled()
            => new() { Code = nameof(UserLockoutNotEnabled), Description = Messages.IdentityUserLockoutNotEnabled };

        public override IdentityError LoginAlreadyAssociated()
            => new() { Code = nameof(LoginAlreadyAssociated), Description = Messages.IdentityLoginAlreadyAssociated };

        public override IdentityError RecoveryCodeRedemptionFailed()
            => new() { Code = nameof(RecoveryCodeRedemptionFailed), Description = Messages.IdentityRecoveryCodeRedemptionFailed };
    }
}
