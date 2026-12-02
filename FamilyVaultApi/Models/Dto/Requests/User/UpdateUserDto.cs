using FamilyVaultApi.Resources;
using System.ComponentModel.DataAnnotations;

namespace FamilyVaultApi.Models.Dto.Requests.User
{
    public class UpdateUserDto
    {
        [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.FirstNameRequired))]
        [StringLength(30, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.FirstNameMax30))]
        public string FirstName { get; set; }
        [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.LastNameRequired))]
        [StringLength(70, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.LastNameMax70))]
        public string LastName { get; set; }
        [Range(0, 150, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.AgeRange))]
        public int Age { get; set; }
        // Opcional: ausente mantém a moeda atual; fora da lista, 400
        public string? Currency { get; set; }
    }
}
