using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FamilyVaultApi.Data;
using FamilyVaultApi.Data.Entities;
using FamilyVaultApi.Models.Internal;
using FamilyVaultApi.Models.Internal.Enums;
using FamilyVaultApi.Services.Service;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyVaultApi.IntegrationTests.Http
{
    // Aprovar com qualquer categoria: confirm com newCategoryName, duplicate-check, use-existing e a troca da
    // sugestão nova pelo id quando o usuário cria a categoria. As contas são gravadas direto no banco.
    public class ChargeApproveAnyCategoryTests : IClassFixture<ApiFixture>
    {
        private const int ExpensePurposeId = 1;
        private const int ExpenseCategoryId = 2;
        private const int ExpenseType = 1;
        private const int FromDefault = -1;

        private static int _amountSeed = 9000;

        private readonly ApiFixture _api;

        public ChargeApproveAnyCategoryTests(ApiFixture api) => _api = api;

        // ---------- confirm com newCategoryName ----------

        [Fact]
        public async Task Confirm_WithNewCategoryName_ShouldCreateUserExpenseCategoryAndTransaction()
        {
            var (userId, client) = await _api.UserClientAsync(0);
            var name = "Categoria " + Guid.NewGuid().ToString("N")[..8];
            var chargeId = await SeedChargeAsync(userId, newNamePt: name);

            var response = await client.PostAsJsonAsync($"/api/charge/{chargeId}/confirm", ConfirmBody(newCategoryName: "  " + name + "  "));

            response.StatusCode.Should().Be(HttpStatusCode.Created);
            var transactionId = (await ReadAsync(response)).GetProperty("transactionId").GetInt32();
            using var db = NewDb();
            var category = await db.Categories.AsNoTracking().SingleAsync(c => c.Description == name);
            category.UserId.Should().Be(userId);
            category.CategoryPurposeId.Should().Be(ExpensePurposeId);
            var transaction = await db.Transactions.AsNoTracking().SingleAsync(t => t.TransactionId == transactionId);
            transaction.CategoryId.Should().Be(category.CategoryId);
            transaction.UserId.Should().Be(userId);
            var charge = await db.Charges.AsNoTracking().SingleAsync(c => c.ChargeId == chargeId);
            charge.Status.Should().Be(ChargeStatus.Confirmed);
            charge.TransactionId.Should().Be(transactionId);
        }

        [Fact]
        public async Task Confirm_WithNewCategoryNameEqualToExisting_ShouldReuseIgnoringCase()
        {
            var (userId, client) = await _api.UserClientAsync(0);
            var name = "Mercado " + Guid.NewGuid().ToString("N")[..8];
            var created = await client.PostAsJsonAsync("/api/category", new { description = name, categoryPurposeId = ExpensePurposeId });
            created.StatusCode.Should().Be(HttpStatusCode.Created);
            var categoryId = (await ReadAsync(created)).GetProperty("categoryId").GetInt32();
            var chargeId = await SeedChargeAsync(userId);

            var response = await client.PostAsJsonAsync($"/api/charge/{chargeId}/confirm", ConfirmBody(newCategoryName: name.ToUpperInvariant()));

            response.StatusCode.Should().Be(HttpStatusCode.Created);
            var transactionId = (await ReadAsync(response)).GetProperty("transactionId").GetInt32();
            using var db = NewDb();
            (await db.Categories.CountAsync(c => c.UserId == userId && c.Description.ToLower() == name.ToLower())).Should().Be(1);
            (await db.Transactions.AsNoTracking().SingleAsync(t => t.TransactionId == transactionId)).CategoryId.Should().Be(categoryId);
        }

        [Theory]
        [InlineData(true, true)]
        [InlineData(false, false)]
        public async Task Confirm_WithBothOrNeitherCategory_ShouldReturnBadRequest(bool withId, bool withName)
        {
            var (userId, client) = await _api.UserClientAsync(0);
            var chargeId = await SeedChargeAsync(userId);

            var response = await client.PostAsJsonAsync($"/api/charge/{chargeId}/confirm",
                ConfirmBody(withId ? ExpenseCategoryId : null, withName ? "Nova categoria" : null));

            response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await LoadChargeAsync(chargeId)).Status.Should().Be(ChargeStatus.PendingReview);
        }

        [Fact]
        public async Task Confirm_WithNewCategoryNameOnHandledCharge_ShouldReturnConflict()
        {
            var (userId, client) = await _api.UserClientAsync(0);
            var chargeId = await SeedChargeAsync(userId);
            (await client.PostAsJsonAsync($"/api/charge/{chargeId}/confirm", ConfirmBody(ExpenseCategoryId))).StatusCode.Should().Be(HttpStatusCode.Created);

            var again = await client.PostAsJsonAsync($"/api/charge/{chargeId}/confirm", ConfirmBody(newCategoryName: "Qualquer " + Guid.NewGuid().ToString("N")[..6]));

            again.StatusCode.Should().Be(HttpStatusCode.Conflict);
        }

        [Fact]
        public async Task Confirm_CreatingCategoryByName_ShouldSwapSuggestionOfOtherPendingChargesWithThatName()
        {
            var (userId, client) = await _api.UserClientAsync(0);
            var name = "Viagem " + Guid.NewGuid().ToString("N")[..8];
            var confirmed = await SeedChargeAsync(userId, newNamePt: name);
            var samePt = await SeedChargeAsync(userId, newNamePt: "  " + name.ToUpperInvariant());
            var sameEn = await SeedChargeAsync(userId, newNamePt: "Passeio " + name, newNameEn: name.ToLowerInvariant());
            var different = await SeedChargeAsync(userId, newNamePt: "Outro " + Guid.NewGuid().ToString("N")[..8]);

            var response = await client.PostAsJsonAsync($"/api/charge/{confirmed}/confirm", ConfirmBody(newCategoryName: name));

            response.StatusCode.Should().Be(HttpStatusCode.Created);
            using var db = NewDb();
            var categoryId = (await db.Categories.AsNoTracking().SingleAsync(c => c.UserId == userId && c.Description == name)).CategoryId;
            foreach (var id in new[] { samePt, sameEn })
            {
                var charge = await LoadChargeAsync(id);
                charge.SuggestedCategoryId.Should().Be(categoryId);
                charge.SuggestedNewCategoryNamePt.Should().BeNull();
                charge.SuggestedNewCategoryNameEn.Should().BeNull();
            }
            var untouched = await LoadChargeAsync(different);
            untouched.SuggestedCategoryId.Should().BeNull();
            untouched.SuggestedNewCategoryNamePt.Should().NotBeNull();
        }

        [Fact]
        public async Task Confirm_WithNewCategoryNameEqualToIncomeCategory_ShouldReturnConflict()
        {
            var (userId, client) = await _api.UserClientAsync(0);
            var name = "Renda " + Guid.NewGuid().ToString("N")[..8];
            var income = await client.PostAsJsonAsync("/api/category", new { description = name, categoryPurposeId = 2 });
            income.StatusCode.Should().Be(HttpStatusCode.Created);
            var chargeId = await SeedChargeAsync(userId);

            var response = await client.PostAsJsonAsync($"/api/charge/{chargeId}/confirm", ConfirmBody(newCategoryName: name));

            response.StatusCode.Should().Be(HttpStatusCode.Conflict);
            (await LoadChargeAsync(chargeId)).Status.Should().Be(ChargeStatus.PendingReview);
        }

        // ---------- suggestedNewCategoryName ----------

        [Theory]
        [InlineData("en", "Groceries", "Groceries")]
        [InlineData("en-US,en;q=0.9", "Groceries", "Groceries")]
        [InlineData("en", "", "Mercado")]
        [InlineData("en", null, "Mercado")]
        [InlineData("pt-BR", "Groceries", "Mercado")]
        [InlineData(null, "Groceries", "Mercado")]
        public async Task GetCharge_SuggestedNewCategoryName_ShouldFollowAcceptLanguage(string? language, string? en, string expected)
        {
            var (userId, client) = await _api.UserClientAsync(0);
            var chargeId = await SeedChargeAsync(userId, newNamePt: "Mercado", newNameEn: en);
            if (language != null) client.DefaultRequestHeaders.AcceptLanguage.ParseAdd(language);

            var detail = await client.GetAsync($"/api/charge/{chargeId}");
            detail.StatusCode.Should().Be(HttpStatusCode.OK);
            var data = await ReadAsync(detail);
            data.GetProperty("suggestedNewCategoryName").GetString().Should().Be(expected);
            data.GetProperty("suggestedCategoryId").ValueKind.Should().Be(JsonValueKind.Null);

            var list = await client.GetAsync("/api/charge?PageSize=100");
            var items = (await ReadAsync(list)).GetProperty("items").EnumerateArray();
            items.Single(i => i.GetProperty("chargeId").GetInt32() == chargeId)
                .GetProperty("suggestedNewCategoryName").GetString().Should().Be(expected);
        }

        [Fact]
        public async Task GetCharge_WithSuggestedCategoryId_ShouldReturnNullNewCategoryName()
        {
            var (userId, client) = await _api.UserClientAsync(0);
            var chargeId = await SeedChargeAsync(userId, suggestedCategoryId: ExpenseCategoryId);

            var data = await ReadAsync(await client.GetAsync($"/api/charge/{chargeId}"));

            data.GetProperty("suggestedCategoryId").GetInt32().Should().Be(ExpenseCategoryId);
            data.GetProperty("suggestedNewCategoryName").ValueKind.Should().Be(JsonValueKind.Null);
        }

        // ---------- duplicate-check ----------

        [Fact]
        public async Task DuplicateCheck_SameAmountMonthAndNameAsExpense_ShouldMatchIgnoringCaseAndAccents()
        {
            var (userId, client) = await _api.UserClientAsync(0);
            var amount = NewAmount();
            var transactionId = await CreateExpenseAsync(client, "ENERGIA elétrica março", amount, new DateTime(2027, 3, 5));
            var chargeId = await SeedChargeAsync(userId, issuer: "Cia", description: "energia eletrica", amount: amount, due: new DateTime(2027, 3, 20));

            var matches = await DuplicateCheckAsync(client, chargeId);

            var match = matches.Should().ContainSingle().Subject;
            match.GetProperty("kind").GetString().Should().Be("Transaction");
            match.GetProperty("id").GetInt32().Should().Be(transactionId);
            match.GetProperty("amount").GetDecimal().Should().Be(amount);
        }

        [Fact]
        public async Task DuplicateCheck_AgainstAnotherPendingCharge_ShouldReturnKindCharge()
        {
            var (userId, client) = await _api.UserClientAsync(0);
            var amount = NewAmount();
            var due = new DateTime(2027, 4, 10);
            var other = await SeedChargeAsync(userId, issuer: "Água Sul", description: "Fatura", amount: amount, due: due.AddDays(8));
            var chargeId = await SeedChargeAsync(userId, issuer: "AGUA SUL", description: "Conta", amount: amount, due: due);

            var matches = await DuplicateCheckAsync(client, chargeId);

            var match = matches.Should().ContainSingle().Subject;
            match.GetProperty("kind").GetString().Should().Be("Charge");
            match.GetProperty("id").GetInt32().Should().Be(other);
        }

        [Theory]
        [InlineData("outroMes")]
        [InlineData("outroValor")]
        [InlineData("outroNome")]
        public async Task DuplicateCheck_DifferentMonthAmountOrName_ShouldReturnEmpty(string variation)
        {
            var (userId, client) = await _api.UserClientAsync(0);
            var amount = NewAmount();
            await CreateExpenseAsync(client, "Internet fibra", variation == "outroValor" ? amount + 0.01m : amount,
                variation == "outroMes" ? new DateTime(2027, 6, 1) : new DateTime(2027, 5, 2));
            var chargeId = await SeedChargeAsync(userId, issuer: "Telefonia",
                description: variation == "outroNome" ? "Telefonia móvel" : "Internet fibra", amount: amount, due: new DateTime(2027, 5, 20));

            var matches = await DuplicateCheckAsync(client, chargeId);

            matches.Should().BeEmpty();
        }

        [Fact]
        public async Task DuplicateCheck_ChargeWithoutAmountOrDueDate_ShouldReturnEmpty()
        {
            var (userId, client) = await _api.UserClientAsync(0);
            var chargeId = await SeedChargeAsync(userId, amount: null, due: null);

            (await DuplicateCheckAsync(client, chargeId)).Should().BeEmpty();
        }

        [Fact]
        public async Task DuplicateCheck_ShouldIgnoreItselfAndOtherUsers()
        {
            var (userId, client) = await _api.UserClientAsync(0);
            var (otherId, other) = await _api.UserClientAsync(1);
            var amount = NewAmount();
            var due = new DateTime(2027, 7, 15);
            await CreateExpenseAsync(other, "Aluguel", amount, due);
            await SeedChargeAsync(otherId, issuer: "Aluguel", description: "Aluguel", amount: amount, due: due);
            var chargeId = await SeedChargeAsync(userId, issuer: "Aluguel", description: "Aluguel", amount: amount, due: due);

            (await DuplicateCheckAsync(client, chargeId)).Should().BeEmpty();
        }

        [Fact]
        public async Task DuplicateCheck_ChargeOfAnotherUserOrMissing_ShouldReturn403Or404()
        {
            var (userId, _) = await _api.UserClientAsync(0);
            var (_, other) = await _api.UserClientAsync(1);
            var chargeId = await SeedChargeAsync(userId);

            (await other.GetAsync($"/api/charge/{chargeId}/duplicate-check")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await other.GetAsync("/api/charge/99999999/duplicate-check")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        }

        // ---------- use-existing ----------

        [Fact]
        public async Task UseExisting_WithTransactionId_ShouldConfirmWithoutNewExpense()
        {
            var (userId, client) = await _api.UserClientAsync(0);
            var transactionId = await CreateExpenseAsync(client, "Luz", NewAmount(), new DateTime(2027, 3, 5));
            var chargeId = await SeedChargeAsync(userId);
            var before = await CountTransactionsAsync(userId);

            var response = await client.PostAsJsonAsync($"/api/charge/{chargeId}/use-existing", new { transactionId });

            response.StatusCode.Should().Be(HttpStatusCode.OK);
            (await ReadAsync(response)).GetProperty("transactionId").GetInt32().Should().Be(transactionId);
            (await CountTransactionsAsync(userId)).Should().Be(before);
            var charge = await LoadChargeAsync(chargeId);
            charge.Status.Should().Be(ChargeStatus.Confirmed);
            charge.TransactionId.Should().Be(transactionId);
        }

        [Fact]
        public async Task UseExisting_WithChargeId_ShouldConfirmBothWithSameTransaction()
        {
            var (userId, client) = await _api.UserClientAsync(0);
            var newName = "Nova " + Guid.NewGuid().ToString("N")[..8];
            var target = await SeedChargeAsync(userId, newNamePt: newName);
            var chargeId = await SeedChargeAsync(userId);
            var before = await CountTransactionsAsync(userId);

            var response = await client.PostAsJsonAsync($"/api/charge/{chargeId}/use-existing", new { chargeId = target });

            response.StatusCode.Should().Be(HttpStatusCode.OK);
            var transactionId = (await ReadAsync(response)).GetProperty("transactionId").GetInt32();
            (await CountTransactionsAsync(userId)).Should().Be(before + 1);
            var a = await LoadChargeAsync(target);
            var b = await LoadChargeAsync(chargeId);
            a.Status.Should().Be(ChargeStatus.Confirmed);
            b.Status.Should().Be(ChargeStatus.Confirmed);
            a.TransactionId.Should().Be(transactionId);
            b.TransactionId.Should().Be(transactionId);
            using var db = NewDb();
            (await db.Categories.CountAsync(c => c.UserId == userId && c.Description == newName)).Should().Be(1);
        }

        [Fact]
        public async Task UseExisting_WithChargeIdLackingDescription_ShouldReturnBadRequest()
        {
            var (userId, client) = await _api.UserClientAsync(0);
            var target = await SeedChargeAsync(userId, description: null);
            var chargeId = await SeedChargeAsync(userId);

            var response = await client.PostAsJsonAsync($"/api/charge/{chargeId}/use-existing", new { chargeId = target });

            response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await LoadChargeAsync(chargeId)).Status.Should().Be(ChargeStatus.PendingReview);
            (await LoadChargeAsync(target)).Status.Should().Be(ChargeStatus.PendingReview);
        }

        [Fact]
        public async Task UseExisting_WithChargeIdWithoutSuggestion_ShouldReturnBadRequest()
        {
            var (userId, client) = await _api.UserClientAsync(0);
            var target = await SeedChargeAsync(userId, suggestedCategoryId: null);
            var chargeId = await SeedChargeAsync(userId);

            var response = await client.PostAsJsonAsync($"/api/charge/{chargeId}/use-existing", new { chargeId = target });

            response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }

        [Theory]
        [InlineData(true, true)]
        [InlineData(false, false)]
        public async Task UseExisting_WithBothOrNeitherTarget_ShouldReturnBadRequest(bool withTransaction, bool withCharge)
        {
            var (userId, client) = await _api.UserClientAsync(0);
            var transactionId = await CreateExpenseAsync(client, "Luz", NewAmount(), new DateTime(2027, 3, 5));
            var target = await SeedChargeAsync(userId, suggestedCategoryId: ExpenseCategoryId);
            var chargeId = await SeedChargeAsync(userId);
            var body = new Dictionary<string, int>();
            if (withTransaction) body["transactionId"] = transactionId;
            if (withCharge) body["chargeId"] = target;

            var response = await client.PostAsJsonAsync($"/api/charge/{chargeId}/use-existing", body);

            response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }

        [Fact]
        public async Task UseExisting_ThisChargeAlreadyHandled_ShouldReturnConflict()
        {
            var (userId, client) = await _api.UserClientAsync(0);
            var transactionId = await CreateExpenseAsync(client, "Luz", NewAmount(), new DateTime(2027, 3, 5));
            var chargeId = await SeedChargeAsync(userId, status: ChargeStatus.Dismissed);

            var response = await client.PostAsJsonAsync($"/api/charge/{chargeId}/use-existing", new { transactionId });

            response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        }

        [Fact]
        public async Task UseExisting_OtherChargeAlreadyHandled_ShouldReturnConflict()
        {
            var (userId, client) = await _api.UserClientAsync(0);
            var target = await SeedChargeAsync(userId, status: ChargeStatus.Confirmed);
            var chargeId = await SeedChargeAsync(userId);

            var response = await client.PostAsJsonAsync($"/api/charge/{chargeId}/use-existing", new { chargeId = target });

            response.StatusCode.Should().Be(HttpStatusCode.Conflict);
            (await LoadChargeAsync(chargeId)).Status.Should().Be(ChargeStatus.PendingReview);
        }

        [Fact]
        public async Task UseExisting_TargetOfAnotherUserOrMissing_ShouldBeRejected()
        {
            var (userId, client) = await _api.UserClientAsync(0);
            var (otherId, other) = await _api.UserClientAsync(1);
            var foreignTransaction = await CreateExpenseAsync(other, "Alheia", NewAmount(), new DateTime(2027, 3, 5));
            var foreignCharge = await SeedChargeAsync(otherId, suggestedCategoryId: ExpenseCategoryId);
            var chargeId = await SeedChargeAsync(userId);

            var byTransaction = await client.PostAsJsonAsync($"/api/charge/{chargeId}/use-existing", new { transactionId = foreignTransaction });
            var byCharge = await client.PostAsJsonAsync($"/api/charge/{chargeId}/use-existing", new { chargeId = foreignCharge });
            var missing = await client.PostAsJsonAsync($"/api/charge/{chargeId}/use-existing", new { transactionId = 99999999 });

            byTransaction.StatusCode.Should().BeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.NotFound);
            byCharge.StatusCode.Should().BeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.NotFound);
            missing.StatusCode.Should().Be(HttpStatusCode.NotFound);
            (await LoadChargeAsync(chargeId)).Status.Should().Be(ChargeStatus.PendingReview);
            (await LoadChargeAsync(foreignCharge)).Status.Should().Be(ChargeStatus.PendingReview);
        }

        [Fact]
        public async Task UseExisting_WithItsOwnChargeId_ShouldReturnBadRequest()
        {
            var (userId, client) = await _api.UserClientAsync(0);
            var chargeId = await SeedChargeAsync(userId);

            var response = await client.PostAsJsonAsync($"/api/charge/{chargeId}/use-existing", new { chargeId });

            response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await LoadChargeAsync(chargeId)).Status.Should().Be(ChargeStatus.PendingReview);
        }

        [Fact]
        public async Task UseExisting_WithIncomeTransaction_ShouldReturnNotFound()
        {
            var (userId, client) = await _api.UserClientAsync(0);
            var incomeCategory = await client.PostAsJsonAsync("/api/category",
                new { description = "Renda " + Guid.NewGuid().ToString("N")[..8], categoryPurposeId = 2 });
            incomeCategory.StatusCode.Should().Be(HttpStatusCode.Created);
            var income = await client.PostAsJsonAsync("/api/transaction", new
            {
                categoryId = (await ReadAsync(incomeCategory)).GetProperty("categoryId").GetInt32(),
                transactionTypeId = 2,
                description = "Salário",
                amount = NewAmount(),
                transactionDate = new DateTime(2027, 3, 5)
            });
            income.StatusCode.Should().Be(HttpStatusCode.Created, await income.Content.ReadAsStringAsync());
            var transactionId = (await ReadAsync(income)).GetProperty("transactionId").GetInt32();
            var chargeId = await SeedChargeAsync(userId);

            var response = await client.PostAsJsonAsync($"/api/charge/{chargeId}/use-existing", new { transactionId });

            response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        }

        [Fact]
        public async Task UseExisting_WithTransactionOfAnotherUser_ShouldReturnForbidden()
        {
            var (userId, client) = await _api.UserClientAsync(0);
            var (_, other) = await _api.UserClientAsync(1);
            var foreign = await CreateExpenseAsync(other, "Alheia 2", NewAmount(), new DateTime(2027, 3, 5));
            var chargeId = await SeedChargeAsync(userId);

            var response = await client.PostAsJsonAsync($"/api/charge/{chargeId}/use-existing", new { transactionId = foreign });

            response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }

        [Fact]
        public async Task UseExisting_ChargeOfAnotherUser_ShouldBeRejected()
        {
            var (userId, _) = await _api.UserClientAsync(0);
            var (_, other) = await _api.UserClientAsync(1);
            var chargeId = await SeedChargeAsync(userId);

            var response = await other.PostAsJsonAsync($"/api/charge/{chargeId}/use-existing", new { transactionId = 1 });

            response.StatusCode.Should().BeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.NotFound);
        }

        // ---------- criar categoria com o nome sugerido ----------

        [Fact]
        public async Task CreateCategory_WithNameEqualToSuggestedNew_ShouldSwapSuggestionForId()
        {
            var (userId, client) = await _api.UserClientAsync(0);
            var name = "Pet " + Guid.NewGuid().ToString("N")[..8];
            var chargeId = await SeedChargeAsync(userId, newNamePt: name, newNameEn: name + " EN");
            var untouched = await SeedChargeAsync(userId, newNamePt: "Outro " + Guid.NewGuid().ToString("N")[..8]);

            var created = await client.PostAsJsonAsync("/api/category", new { description = "  " + name.ToUpperInvariant() + " ", categoryPurposeId = ExpensePurposeId });

            created.StatusCode.Should().Be(HttpStatusCode.Created);
            var categoryId = (await ReadAsync(created)).GetProperty("categoryId").GetInt32();
            var charge = await LoadChargeAsync(chargeId);
            charge.SuggestedCategoryId.Should().Be(categoryId);
            charge.SuggestedNewCategoryNamePt.Should().BeNull();
            charge.SuggestedNewCategoryNameEn.Should().BeNull();
            var other = await LoadChargeAsync(untouched);
            other.SuggestedCategoryId.Should().BeNull();
            other.SuggestedNewCategoryNamePt.Should().NotBeNull();
        }

        [Fact]
        public async Task CreateCategory_WithNameEqualToSuggestedEnglish_ShouldSwapSuggestionForId()
        {
            var (userId, client) = await _api.UserClientAsync(0);
            var en = "Pharmacy " + Guid.NewGuid().ToString("N")[..8];
            var chargeId = await SeedChargeAsync(userId, newNamePt: "Farmácia " + en, newNameEn: en);

            var created = await client.PostAsJsonAsync("/api/category", new { description = en, categoryPurposeId = ExpensePurposeId });

            created.StatusCode.Should().Be(HttpStatusCode.Created);
            (await LoadChargeAsync(chargeId)).SuggestedCategoryId.Should().Be((await ReadAsync(created)).GetProperty("categoryId").GetInt32());
        }

        // ---------- processador (etapas 1 e 3) ----------

        [Fact]
        public async Task Process_WithNewCategoryNames_ShouldStoreThemAndNoCategoryId()
        {
            var (userId, _) = await _api.NewUserAsync();
            var charge = await ProcessDocumentAsync(userId, new ChargeExtractionResult
            {
                IsCharge = true, Issuer = "Pet Shop", Description = "Banho", Amount = NewAmount(), DueDate = DateTime.UtcNow.Date.AddDays(9),
                NewCategoryNamePt = "Animais " + Guid.NewGuid().ToString("N")[..6], NewCategoryNameEn = "Pets"
            });

            charge.SuggestedCategoryId.Should().BeNull();
            charge.SuggestedNewCategoryNamePt.Should().StartWith("Animais ");
            charge.SuggestedNewCategoryNameEn.Should().Be("Pets");
            charge.NeedsCategorySuggestion.Should().BeFalse();
        }

        [Fact]
        public async Task Process_WithNewNameEqualToExistingCategory_ShouldConvertToTheCategoryId()
        {
            var (userId, client) = await _api.UserClientAsync(0);
            var name = "Saúde " + Guid.NewGuid().ToString("N")[..8];
            var created = await client.PostAsJsonAsync("/api/category", new { description = name, categoryPurposeId = ExpensePurposeId });
            var categoryId = (await ReadAsync(created)).GetProperty("categoryId").GetInt32();

            var charge = await ProcessDocumentAsync(userId, new ChargeExtractionResult
            {
                IsCharge = true, Issuer = "Clínica", Description = "Consulta", Amount = NewAmount(), DueDate = DateTime.UtcNow.Date.AddDays(9),
                NewCategoryNamePt = "  " + name.ToUpperInvariant() + " ", NewCategoryNameEn = "Health"
            });

            charge.SuggestedCategoryId.Should().Be(categoryId);
            charge.SuggestedNewCategoryNamePt.Should().BeNull();
            charge.SuggestedNewCategoryNameEn.Should().BeNull();
        }

        [Fact]
        public async Task SuggestionProcessor_WithNewNames_ShouldWriteBothNamesAndClearTheMark()
        {
            var (userId, _) = await _api.UserClientAsync(0);
            var chargeId = await SeedChargeAsync(userId, suggestedCategoryId: null);
            using (var db = NewDb())
            {
                var entity = await db.Charges.SingleAsync(c => c.ChargeId == chargeId);
                entity.NeedsCategorySuggestion = true;
                await db.SaveChangesAsync();
            }
            var extractor = _api.Factory.ChargeExtractor;
            extractor.SuggestCategories = input => input.Charges.ToDictionary(c => c.ChargeId,
                _ => new ChargeCategorySuggestion(null, "Streaming", "Streaming EN"));
            try
            {
                using var scope = _api.Factory.Services.CreateScope();
                var suggester = scope.ServiceProvider.GetRequiredService<ChargeCategorySuggestionProcessor>();
                var rounds = 0;
                while (await suggester.ProcessNextAsync(CancellationToken.None))
                    (++rounds).Should().BeLessThan(100);
            }
            finally
            {
                extractor.SuggestCategories = null;
            }

            var charge = await LoadChargeAsync(chargeId);
            charge.SuggestedCategoryId.Should().BeNull();
            charge.SuggestedNewCategoryNamePt.Should().Be("Streaming");
            charge.SuggestedNewCategoryNameEn.Should().Be("Streaming EN");
            charge.NeedsCategorySuggestion.Should().BeFalse();
        }

        // ---------- Helpers ----------

        private async Task<Charge> ProcessDocumentAsync(string userId, ChargeExtractionResult result)
        {
            var marker = $"M{Guid.NewGuid():N}";
            _api.Factory.ChargeExtractor.Returns(marker, result);
            int documentId;
            using (var db = NewDb())
            {
                var document = new InboundDocument
                {
                    UserId = userId,
                    Source = InboundDocumentSource.Upload,
                    ExternalId = "upload:" + marker,
                    ReceivedAt = DateTime.UtcNow,
                    Status = InboundDocumentStatus.Pending,
                    TemporaryContent = System.Text.Encoding.ASCII.GetBytes($"%PDF-1.4\n% {marker}\n"),
                    ContentType = "application/pdf",
                    CreatedAt = DateTime.UtcNow
                };
                db.InboundDocuments.Add(document);
                await db.SaveChangesAsync();
                documentId = document.InboundDocumentId;
            }
            using (var scope = _api.Factory.Services.CreateScope())
            {
                var processor = scope.ServiceProvider.GetRequiredService<ChargeDocumentProcessor>();
                var processed = 0;
                while (await processor.ProcessNextAsync(CancellationToken.None))
                    (++processed).Should().BeLessThan(500);
            }
            using var read = NewDb();
            return await read.Charges.AsNoTracking().SingleAsync(c => c.InboundDocumentId == documentId);
        }

        private static decimal NewAmount() => Interlocked.Increment(ref _amountSeed) + 0.43m;

        private static object ConfirmBody(int? categoryId = null, string? newCategoryName = null) => new
        {
            description = "Conta confirmada",
            amount = 150.25m,
            dueDate = DateTime.UtcNow.Date.AddDays(10),
            categoryId,
            newCategoryName
        };

        private DatabaseContext NewDb() => _api.Factory.Services.CreateScope().ServiceProvider.GetRequiredService<DatabaseContext>();

        private static async Task<JsonElement> ReadAsync(HttpResponseMessage response)
        {
            var envelope = await response.ReadEnvelopeAsync<JsonElement>();
            return envelope.Data;
        }

        private static async Task<List<JsonElement>> DuplicateCheckAsync(HttpClient client, int chargeId)
        {
            var response = await client.GetAsync($"/api/charge/{chargeId}/duplicate-check");
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            return (await ReadAsync(response)).GetProperty("matches").EnumerateArray().ToList();
        }

        private static async Task<int> CreateExpenseAsync(HttpClient client, string description, decimal amount, DateTime date)
        {
            var response = await client.PostAsJsonAsync("/api/transaction", new
            {
                categoryId = ExpenseCategoryId,
                transactionTypeId = ExpenseType,
                description,
                amount,
                transactionDate = date
            });
            response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
            return (await ReadAsync(response)).GetProperty("transactionId").GetInt32();
        }

        private async Task<int> CountTransactionsAsync(string userId)
        {
            using var db = NewDb();
            return await db.Transactions.CountAsync(t => t.UserId == userId);
        }

        private async Task<Charge> LoadChargeAsync(int chargeId)
        {
            using var db = NewDb();
            return await db.Charges.AsNoTracking().SingleAsync(c => c.ChargeId == chargeId);
        }

        // Conta pronta para aprovar: por padrão com descrição, valor, vencimento e sugestão (nome novo ou id).
        // suggestedCategoryId omitido = id de despesa, a menos que haja nome novo; null explícito = sem id.
        private async Task<int> SeedChargeAsync(string userId, string? issuer = "Emissor", string? description = "Descrição da conta",
            decimal? amount = 150.25m, DateTime? due = null, int? suggestedCategoryId = FromDefault, string? newNamePt = null,
            string? newNameEn = null, ChargeStatus status = ChargeStatus.PendingReview)
        {
            if (amount == null) due = null;
            else due ??= DateTime.UtcNow.Date.AddDays(10);
            int? categoryId = suggestedCategoryId == FromDefault ? (newNamePt == null ? ExpenseCategoryId : null) : suggestedCategoryId;

            using var db = NewDb();
            var document = new InboundDocument
            {
                UserId = userId,
                Source = InboundDocumentSource.Upload,
                ExternalId = "upload:" + Guid.NewGuid().ToString("N"),
                ReceivedAt = DateTime.UtcNow,
                Status = InboundDocumentStatus.Done,
                CreatedAt = DateTime.UtcNow
            };
            db.InboundDocuments.Add(document);
            await db.SaveChangesAsync();
            var charge = new Charge
            {
                UserId = userId,
                InboundDocumentId = document.InboundDocumentId,
                Issuer = issuer,
                Description = description,
                Amount = amount,
                DueDate = due,
                SuggestedCategoryId = categoryId,
                SuggestedNewCategoryNamePt = newNamePt,
                SuggestedNewCategoryNameEn = newNameEn,
                Status = status,
                CreatedAt = DateTime.UtcNow
            };
            db.Charges.Add(charge);
            await db.SaveChangesAsync();
            return charge.ChargeId;
        }
    }
}
