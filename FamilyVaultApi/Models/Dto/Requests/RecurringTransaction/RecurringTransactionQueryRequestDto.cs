using FamilyVaultApi.Models.Internal.Enums;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace FamilyVaultApi.Models.Dto.Requests.RecurringTransaction
{
    public class RecurringTransactionQueryRequestDto : PagedFilterDto
    {
        public RecurringStatus? Status { get; set; }
        // Só vale para Administrator ou ManageTransactions; o User sempre vê as próprias
        public string? UserId { get; set; }

        // Preenchido pelo service para a conta demo; não vem da query string
        [BindNever]
        public bool DemoOnly { get; set; }
    }
}
