using FamilyVaultApi.Common.Validators.DtoValidators;
using FamilyVaultApi.Resources;
using System.ComponentModel.DataAnnotations;

namespace FamilyVaultApi.Models.Dto.Requests.Account
{
    public class LoginRequestDto
    {
        [PhoneValidatorCustom]
        public string? Phone { get; init; }
        public string? Email { get; init; }
        [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.PasswordFieldRequired))]
        public string Password { get; init; }               
    }
}
