using FamilyVaultApi.Common.Validators.DtoValidators;
using FamilyVaultApi.Resources;
using System.ComponentModel.DataAnnotations;

namespace FamilyVaultApi.Models.Dto.Requests.Account
{
    public class CreateAccountRequestDto
    {
        [PhoneValidatorCustomRequired]
        public string? PhoneNumber { get; init; }
        public string? Email { get; init; }
        [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.PasswordFieldRequired))]
        public string Password { get; init; }      
        [StringLength(30, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.FirstNameMax30))]
        [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.FirstNameRequired))]
        public string FirstName { get; init; }
        [StringLength(70, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.LastNameMax70))]
        [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.LastNameRequired))]
        public string LastName { get; init; }
        [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.PasswordConfirmationRequiredNoPeriod))]
        public string PasswordConfirm { get; init; }

        [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.AgeRequired))]
        [Range(0, 150, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.AgeRange))]
        public int Age { get; init; }
    }
}
