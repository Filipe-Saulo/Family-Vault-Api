using FamilyVaultApi.Resources;
using System.ComponentModel.DataAnnotations;

namespace FamilyVaultApi.Models.Dto.Requests.Account
{
    public class RegistrationCodeRequestDto
    {
        // Sem validador de formato: telefone ou e-mail inválido também responde 202, para não revelar quais contas existem
        [StringLength(30, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.InvalidPhone))]
        public string? PhoneNumber { get; set; }
        [StringLength(254, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.InvalidEmail))]
        public string? Email { get; set; }
    }
}
