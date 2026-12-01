using FamilyVaultApi.Common.Validators.DtoValidators;
using FamilyVaultApi.Resources;
using System.ComponentModel.DataAnnotations;

namespace FamilyVaultApi.Models.Dto.Requests.User
{
    public class CreateUserRequestDto
    {
        [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.FirstNameRequired))]
        [StringLength(30, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.FirstNameMax30))]
        public string FirstName { get; set; }
        [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.LastNameRequired))]
        [StringLength(70, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.LastNameMax70))]
        public string LastName { get; set; }
        [Range(0, 150, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.AgeRange))]
        public int Age { get; set; }
        [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.PasswordFieldRequired))]
        public string Password { get; set; }
        [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.PasswordConfirmationRequiredNoPeriod))]
        public string PasswordConfirm { get; set; }
        [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.RoleRequired))]
        [RegularExpression("^(Administrator|User)$", ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.RoleMustBeAdministratorOrUser))]
        public string Role { get; set; }
        [StringLength(256, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.EmailMax256))]
        public string? Email { get; set; }
        [PhoneValidatorCustom]
        public string? PhoneNumber { get; set; }
    }
}
