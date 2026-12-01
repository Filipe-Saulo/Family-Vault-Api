using FamilyVaultApi.Data.Entities;
using FamilyVaultApi.Resources;
using System.ComponentModel.DataAnnotations;

namespace FamilyVaultApi.Models.Dto.Requests.McpToken
{
    public class CreateMcpTokenDto
    {
        [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.McpTokenNameRequired))]
        [MaxLength(PersonalAccessToken.MaxNameLength, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.McpTokenNameMax100))]
        public string Name { get; set; } = string.Empty;

        // 30, 90 ou 365; sem o campo, 90
        public int? ExpiresInDays { get; set; }
    }
}
