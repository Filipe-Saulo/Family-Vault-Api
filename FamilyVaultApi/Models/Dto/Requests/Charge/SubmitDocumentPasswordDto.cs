using FamilyVaultApi.Resources;
using System.ComponentModel.DataAnnotations;

namespace FamilyVaultApi.Models.Dto.Requests.Charge
{
    public class SubmitDocumentPasswordDto
    {
        [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.DocumentPasswordRequired))]
        [StringLength(100, MinimumLength = 1, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.DocumentPasswordLength))]
        public string Password { get; set; } = string.Empty;
        // Só vale para documento do Gmail com remetente
        public bool RememberForSender { get; set; }
    }
}
