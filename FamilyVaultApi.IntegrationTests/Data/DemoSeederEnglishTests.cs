using FamilyVaultApi.Data;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace FamilyVaultApi.IntegrationTests.Data
{
    // A demo passou a ter a família fictícia em inglês; instalações antigas têm os dados em português
    public class DemoSeederEnglishTests
    {
        private static readonly Dictionary<string, string> LegacyCategories = new()
        {
            ["Housing"] = "Moradia",
            ["Health"] = "Saúde",
            ["Utilities"] = "Contas da casa",
            ["Allowance"] = "Mesada"
        };

        private static readonly Dictionary<string, string> LegacyDescriptions = new()
        {
            ["Salary"] = "Salário",
            ["Rent"] = "Aluguel",
            ["Groceries"] = "Supermercado",
            ["Fuel"] = "Combustível",
            ["Restaurant"] = "Restaurante",
            ["Movies"] = "Cinema",
            ["Allowance"] = "Mesada",
            ["Snack"] = "Lanche"
        };

        private static readonly string[] EnglishPersonalCategories = { "Allowance", "Freelance", "Health", "Housing", "Utilities" };

        [Fact]
        public async Task Seed_OnAFreshDatabase_ShouldCreateTheFamilyInEnglish()
        {
            using var factory = DemoFactory();
            var context = Context(factory);

            var transactions = await context.Transactions.AsNoTracking().Where(t => t.User.IsDemo).ToListAsync();
            transactions.Should().NotBeEmpty();
            transactions.Select(t => t.Description).Should().Contain(new[] { "Salary", "Rent", "Groceries" });
            transactions.Select(t => t.Description).Should().NotContain(LegacyDescriptions.Values.Distinct().Where(d => d != "Internet"));

            var personal = await PersonalCategoriesAsync(context);
            personal.Select(c => c.Description).Distinct().Should().BeEquivalentTo(EnglishPersonalCategories);
            personal.Should().NotContain(c => LegacyCategories.Values.Contains(c.Description));
        }

        [Fact]
        public async Task Seed_WhenDemoDataIsStillInPortuguese_ShouldLeaveOnlyEnglishWithoutDuplicatingAndKeepGlobalCategories()
        {
            using var factory = DemoFactory();
            var globalBefore = await GlobalCategoriesAsync(Context(factory));
            var countBefore = await DemoTransactionCountAsync(Context(factory));
            var personalBefore = await PersonalCategoriesAsync(Context(factory));
            await MakeDemoDataPortugueseAsync(factory);

            await RunSeedAsync(factory, DateTime.UtcNow);

            var context = Context(factory);
            var transactions = await context.Transactions.AsNoTracking().Where(t => t.User.IsDemo).ToListAsync();
            transactions.Select(t => t.Description).Should().NotContain(LegacyDescriptions.Values.Where(d => d != "Internet"));
            transactions.Select(t => t.Description).Should().Contain(new[] { "Salary", "Rent", "Groceries" });
            transactions.Count.Should().Be(countBefore);
            // "Groceries" aparece mais de uma vez no mês, em dias diferentes: nenhum (usuário, descrição, dia) repete
            transactions.GroupBy(t => (t.UserId, t.Description, t.TransactionDate)).Should().OnlyContain(g => g.Count() == 1);

            var personal = await PersonalCategoriesAsync(context);
            personal.Should().NotContain(c => LegacyCategories.Values.Contains(c.Description));
            personal.Select(c => c.Description).Distinct().Should().BeEquivalentTo(EnglishPersonalCategories);
            personal.Should().HaveCount(personalBefore.Count);
            personal.GroupBy(c => (c.UserId, c.Description)).Should().OnlyContain(g => g.Count() == 1);

            (await GlobalCategoriesAsync(context)).Should().BeEquivalentTo(globalBefore);
        }

        [Fact]
        public async Task Seed_WhenRunAgainOnEnglishData_ShouldNotChangeThem()
        {
            using var factory = DemoFactory();
            var before = (await Context(factory).Transactions.AsNoTracking().Where(t => t.User.IsDemo).Select(t => t.TransactionId).ToListAsync());

            await RunSeedAsync(factory, DateTime.UtcNow);

            var after = (await Context(factory).Transactions.AsNoTracking().Where(t => t.User.IsDemo).Select(t => t.TransactionId).ToListAsync());
            after.Should().BeEquivalentTo(before);
        }

        private static FamilyVaultApiFactory DemoFactory() => new(null, null, settings: new Dictionary<string, string?>
        {
            ["DemoSeed:Enabled"] = "true",
            ["DemoSeed:Email"] = "demo-i18n@integration.test",
            ["DemoSeed:Password"] = "Demo@Senha123"
        });

        private static DatabaseContext Context(FamilyVaultApiFactory factory) =>
            factory.Services.CreateScope().ServiceProvider.GetRequiredService<DatabaseContext>();

        private static async Task RunSeedAsync(FamilyVaultApiFactory factory, DateTime utcNow)
        {
            using var scope = factory.Services.CreateScope();
            var configuration = scope.ServiceProvider.GetRequiredService<IConfiguration>();
            await DemoSeeder.SeedAsync(scope.ServiceProvider, configuration, utcNow, NullLogger.Instance);
        }

        // Reproduz a demo de antes: categorias pessoais e descrições em português
        private static async Task MakeDemoDataPortugueseAsync(FamilyVaultApiFactory factory)
        {
            var context = Context(factory);
            var demoIds = await context.Users.Where(u => u.IsDemo).Select(u => u.Id).ToListAsync();

            foreach (var category in await context.Categories.Where(c => c.UserId != null && demoIds.Contains(c.UserId)).ToListAsync())
            {
                if (LegacyCategories.TryGetValue(category.Description, out var old))
                    category.Description = old;
            }

            foreach (var transaction in await context.Transactions.Where(t => demoIds.Contains(t.UserId)).ToListAsync())
            {
                if (LegacyDescriptions.TryGetValue(transaction.Description, out var old))
                    transaction.Description = old;
            }

            await context.SaveChangesAsync();
        }

        private static async Task<List<FamilyVaultApi.Data.Entities.Category>> PersonalCategoriesAsync(DatabaseContext context)
        {
            var demoIds = await context.Users.Where(u => u.IsDemo).Select(u => u.Id).ToListAsync();
            return await context.Categories.AsNoTracking().Where(c => c.UserId != null && demoIds.Contains(c.UserId)).ToListAsync();
        }

        private static async Task<List<(int Id, string Description)>> GlobalCategoriesAsync(DatabaseContext context) =>
            (await context.Categories.AsNoTracking().Where(c => c.UserId == null).OrderBy(c => c.CategoryId).ToListAsync())
                .Select(c => (c.CategoryId, c.Description)).ToList();

        private static Task<int> DemoTransactionCountAsync(DatabaseContext context) =>
            context.Transactions.CountAsync(t => t.User.IsDemo);
    }
}
