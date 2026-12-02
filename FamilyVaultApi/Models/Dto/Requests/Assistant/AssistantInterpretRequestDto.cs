using FamilyVaultApi.Resources;
using System.ComponentModel.DataAnnotations;

namespace FamilyVaultApi.Models.Dto.Requests.Assistant
{
    public class AssistantInterpretRequestDto
    {
        [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.AssistantTextRequired))]
        [StringLength(500, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.AssistantTextMax500))]
        public string Text { get; set; } = string.Empty;
    }
}
