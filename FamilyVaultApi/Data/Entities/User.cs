using Microsoft.AspNetCore.Identity;
using System.ComponentModel.DataAnnotations.Schema;

namespace FamilyVaultApi.Data.Entities
{
    public class User : IdentityUser
    {
        public string FirstName { get; set; }
        public string LastName { get; set; }        
        public string FullName { get; set; }
        public int? Age { get; set; }
        public DateTime RegisteredAt { get; set; }
        public DateTime? UpdatedAt { get; set; }
        public DateTime LastLogin { get; set; }

        // Usuário da demonstração pública, criado pelo DemoSeeder
        public bool IsDemo { get; set; }

        // Moeda do usuário (ISO 4217, lista em Common/Currencies); vale para o que for criado depois da troca
        public string Currency { get; set; } = Common.Currencies.Default;

        public virtual ICollection<Transaction> Transactions { get; set; }

    }
}
