using FamilyVaultApi.Common.Validators.DtoValidators;
using FamilyVaultApi.Resources;
using System.ComponentModel.DataAnnotations;

namespace FamilyVaultApi.Models.Dto.Requests.User
{
    public class ChangeUserRoleDto
    {
        [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.RoleRequired))]
        [RegularExpression("^(Administrator|User)$", ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.RoleMustBeAdministratorOrUser))]
        public string Role { get; set; }

        // Só usados quando a conta ainda não tem o dado de login do novo papel
        [StringLength(256, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.EmailMax256))]
        public string? Email { get; set; }
        [PhoneValidatorCustom]
        public string? PhoneNumber { get; set; }
    }
}
