using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using FamilyVaultApi.Models.Internal;
using FamilyVaultApi.Services.Service;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using static FamilyVaultApi.IntegrationTests.Http.CurrencyTestSupport;

namespace FamilyVaultApi.IntegrationTests.Http
{
    // Contas lidas pela IA em outra moeda (upload, o mesmo caminho do Gmail depois do documento): conversão para a moeda
    // do usuário, original guardado, aprovação e duplicata entre moedas. O extrator e a Frankfurter são falsos.
    // Cotação do dia gravada no banco: USD 1,25 e BRL 6 por EUR, ou seja, 1 USD = 4,80 BRL.
    public class ChargeCurrencyTests : IClassFixture<CurrencyApiFixture>
    {
        private static int _amountSeed = 9000;

        private readonly CurrencyApiFixture _api;

        public ChargeCurrencyTests(CurrencyApiFixture api)
        {
            _api = api;
            _api.Factory.Frankfurter.Reset();
        }

        private FakeChargeExtractor Extractor => _api.Factory.ChargeExtractor;

        private Task SeedTodayAsync() =>
            SeedRatesAsync(_api.Factory, DateTime.UtcNow.Date, ("USD", 1.25m), ("BRL", 6m));

        // ---------- Listagem e detalhe ----------

        [Fact]
        public async Task GetCharge_InUsdForABrlUser_ShouldShowTheOriginalAndTheConvertedAmount()
        {
            await SeedTodayAsync();
            var (_, user) = await _api.NewUserClientAsync();

            var charge = await NewChargeAsync(user, "USD", 20m, DueIn(10));

            charge.Currency.Should().Be("USD");
            charge.Amount.Should().Be(20m);
            charge.ConvertedAmount.Should().Be(96.00m);
            charge.UserCurrency.Should().Be("BRL");

            var detail = await GetChargeAsync(user, charge.ChargeId);
            detail.ConvertedAmount.Should().Be(96.00m);
            detail.UserCurrency.Should().Be("BRL");
        }

        [Theory]
        [InlineData(null)]
        [InlineData("XXX")]
        public async Task GetCharge_WithoutAValidCurrencyFromTheExtractor_ShouldBeBrlAndNotConverted(string? read)
        {
            var (_, user) = await _api.NewUserClientAsync();

            var charge = await NewChargeAsync(user, read, 150m, DueIn(10));

            charge.Currency.Should().Be("BRL");
            charge.ConvertedAmount.Should().BeNull();
            charge.UserCurrency.Should().BeNull();
        }

        [Fact]
        public async Task GetCharge_InTheUsersOwnCurrency_ShouldNotBeConverted()
        {
            var (_, user) = await _api.NewUserClientAsync();
            await UseCurrencyAsync(user, "USD");

            var charge = await NewChargeAsync(user, "USD", 20m, DueIn(10));

            charge.ConvertedAmount.Should().BeNull();
        }

        [Fact]
        public async Task GetCharge_WhenNoRateExistsAnywhere_ShouldAnswer200WithoutConvertedAmount()
        {
            // AUD nunca é cotada neste banco e a fonte falsa não publica nada
            var (_, user) = await _api.NewUserClientAsync();

            var charge = await NewChargeAsync(user, "AUD", 20m, DueIn(10));

            charge.Currency.Should().Be("AUD");
            charge.ConvertedAmount.Should().BeNull();
            (await GetChargeAsync(user, charge.ChargeId)).ChargeId.Should().Be(charge.ChargeId);
        }

        // ---------- Aprovar ----------

        [Fact]
        public async Task Confirm_WithTheConvertedAmount_ShouldCreateTheExpenseInTheUsersCurrencyKeepingTheOriginal()
        {
            // Falha 15
            await SeedTodayAsync();
            var (_, user) = await _api.NewUserClientAsync();
            var charge = await NewChargeAsync(user, "USD", 20m, DueIn(10));

            var confirm = await user.PostAsJsonAsync($"/api/charge/{charge.ChargeId}/confirm", new
            {
                description = "Assinatura",
                amount = charge.ConvertedAmount,
                currency = "BRL",
                dueDate = DueIn(10),
                categoryId = ExpenseCategoryId
            });

            confirm.StatusCode.Should().Be(HttpStatusCode.Created);
            var created = (await confirm.ReadEnvelopeAsync<CurrencyTransactionData>()).Data!;
            created.Currency.Should().Be("BRL");
            created.Amount.Should().Be(96.00m);
            created.OriginalAmount.Should().Be(20m);
            created.OriginalCurrency.Should().Be("USD");

            var listed = (await ListTransactionsAsync(user)).Single(t => t.TransactionId == created.TransactionId);
            listed.Currency.Should().Be("BRL");
            listed.OriginalAmount.Should().Be(20m);
            listed.OriginalCurrency.Should().Be("USD");
            (await GetChargeAsync(user, charge.ChargeId)).Status.Should().Be("Confirmed");
        }

        [Fact]
        public async Task UpdateTransaction_ChangingTheAmountOfAConvertedExpense_ShouldDropTheOriginal()
        {
            await SeedTodayAsync();
            var (_, user) = await _api.NewUserClientAsync();
            var charge = await NewChargeAsync(user, "USD", 20m, DueIn(10));
            var confirm = await user.PostAsJsonAsync($"/api/charge/{charge.ChargeId}/confirm", new
            {
                description = "Assinatura",
                amount = charge.ConvertedAmount,
                currency = "BRL",
                dueDate = DueIn(10),
                categoryId = ExpenseCategoryId
            });
            var created = (await confirm.ReadEnvelopeAsync<CurrencyTransactionData>()).Data!;

            // Mesmo valor: o original continua
            var same = await user.PutAsJsonAsync($"/api/transaction/{created.TransactionId}", new
            {
                categoryId = ExpenseCategoryId, transactionTypeId = 1, description = "Igual", amount = created.Amount, transactionDate = DueIn(10)
            });
            (await same.ReadEnvelopeAsync<CurrencyTransactionData>()).Data!.OriginalAmount.Should().Be(20m);

            // Valor novo: o usuário sobrescreveu, o original deixa de valer
            var changed = await user.PutAsJsonAsync($"/api/transaction/{created.TransactionId}", new
            {
                categoryId = ExpenseCategoryId, transactionTypeId = 1, description = "Outro", amount = created.Amount + 1m, transactionDate = DueIn(10)
            });
            changed.StatusCode.Should().Be(HttpStatusCode.OK);
            var updated = (await changed.ReadEnvelopeAsync<CurrencyTransactionData>()).Data!;
            updated.OriginalAmount.Should().BeNull();
            updated.OriginalCurrency.Should().BeNull();
            updated.Currency.Should().Be("BRL");
        }

        [Fact]
        public async Task Confirm_SendingTheOriginalAmount_ShouldConvertAtConfirmationTime()
        {
            await SeedTodayAsync();
            var (_, user) = await _api.NewUserClientAsync();
            var charge = await NewChargeAsync(user, "USD", 20m, DueIn(10));

            var confirm = await user.PostAsJsonAsync($"/api/charge/{charge.ChargeId}/confirm", new
            {
                description = "Assinatura",
                amount = 20m,
                dueDate = DueIn(10),
                categoryId = ExpenseCategoryId
            });

            confirm.StatusCode.Should().Be(HttpStatusCode.Created);
            var created = (await confirm.ReadEnvelopeAsync<CurrencyTransactionData>()).Data!;
            created.Amount.Should().Be(96.00m);
            created.Currency.Should().Be("BRL");
            created.OriginalAmount.Should().Be(20m);
            created.OriginalCurrency.Should().Be("USD");
        }

        [Fact]
        public async Task Confirm_ChargeInTheUsersCurrency_ShouldHaveNoOriginal()
        {
            var (_, user) = await _api.NewUserClientAsync();
            var charge = await NewChargeAsync(user, "BRL", 150m, DueIn(10));

            var confirm = await user.PostAsJsonAsync($"/api/charge/{charge.ChargeId}/confirm", new
            {
                description = "Conta de luz",
                amount = 150m,
                dueDate = DueIn(10),
                categoryId = ExpenseCategoryId
            });

            confirm.StatusCode.Should().Be(HttpStatusCode.Created);
            var created = (await confirm.ReadEnvelopeAsync<CurrencyTransactionData>()).Data!;
            created.Currency.Should().Be("BRL");
            created.OriginalAmount.Should().BeNull();
            created.OriginalCurrency.Should().BeNull();
        }

        [Fact]
        public async Task Confirm_WithNoRateAnywhere_ShouldReturnBadRequestAndKeepTheChargePending()
        {
            var (_, user) = await _api.NewUserClientAsync();
            var charge = await NewChargeAsync(user, "AUD", 20m, DueIn(10));

            var confirm = await user.PostAsJsonAsync($"/api/charge/{charge.ChargeId}/confirm", new
            {
                description = "Sem cotação",
                amount = 20m,
                dueDate = DueIn(10),
                categoryId = ExpenseCategoryId
            });

            confirm.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await GetChargeAsync(user, charge.ChargeId)).Status.Should().Be("PendingReview");
            (await ListTransactionsAsync(user)).Should().BeEmpty();
        }

        // ---------- Duplicata entre moedas ----------

        [Fact]
        public async Task Duplicate_ExpenseInBrlAndChargeInUsdWithTheSameNumber_ShouldNotBeFlagged()
        {
            // Falha 16
            await SeedTodayAsync();
            var (_, user) = await _api.NewUserClientAsync();
            var amount = NewAmount();
            var due = DueIn(20);
            await CreateTransactionAsync(user, amount, due);

            var usd = await NewChargeAsync(user, "USD", amount, due);

            usd.PossibleDuplicateTransactionId.Should().BeNull();
            var check = await user.GetAsync($"/api/charge/{usd.ChargeId}/duplicate-check");
            check.StatusCode.Should().Be(HttpStatusCode.OK);
            (await check.ReadEnvelopeAsync<DuplicateCheckData>()).Data!.Matches.Should().BeEmpty();
        }

        [Fact]
        public async Task Duplicate_ExpenseInBrlAndChargeInBrlWithTheSameNumber_ShouldBeFlagged()
        {
            // Controle do teste acima: na mesma moeda continua sendo duplicata
            var (_, user) = await _api.NewUserClientAsync();
            var amount = NewAmount();
            var due = DueIn(20);
            var expense = await CreateTransactionAsync(user, amount, due);

            var brl = await NewChargeAsync(user, "BRL", amount, due);

            brl.PossibleDuplicateTransactionId.Should().Be(expense.TransactionId);
        }

        [Fact]
        public async Task Duplicate_TwoChargesWithTheSameNumberInDifferentCurrencies_ShouldNotBeFlagged()
        {
            var (_, user) = await _api.NewUserClientAsync();
            var amount = NewAmount();
            var due = DueIn(20);

            var first = await NewChargeAsync(user, "USD", amount, due);
            var second = await NewChargeAsync(user, "EUR", amount, due);

            (await GetChargeAsync(user, first.ChargeId)).PossibleDuplicateChargeId.Should().BeNull();
            (await GetChargeAsync(user, second.ChargeId)).PossibleDuplicateChargeId.Should().BeNull();
        }

        [Fact]
        public async Task Duplicate_TwoChargesWithTheSameNumberInTheSameForeignCurrency_ShouldBeFlaggedBothWays()
        {
            var (_, user) = await _api.NewUserClientAsync();
            var amount = NewAmount();
            var due = DueIn(20);

            var first = await NewChargeAsync(user, "USD", amount, due);
            var second = await NewChargeAsync(user, "USD", amount, due.AddDays(1));

            (await GetChargeAsync(user, second.ChargeId)).PossibleDuplicateChargeId.Should().Be(first.ChargeId);
            (await GetChargeAsync(user, first.ChargeId)).PossibleDuplicateChargeId.Should().Be(second.ChargeId);
        }

        [Fact]
        public async Task Duplicate_NewUsdChargeAgainstAnExpenseBornFromAUsdCharge_ShouldCompareTheOriginalAmount()
        {
            await SeedTodayAsync();
            var (_, user) = await _api.NewUserClientAsync();
            var amount = NewAmount();
            var due = DueIn(25);
            var first = await NewChargeAsync(user, "USD", amount, due);
            var confirm = await user.PostAsJsonAsync($"/api/charge/{first.ChargeId}/confirm", new
            {
                description = "Aprovada",
                amount = first.ConvertedAmount,
                currency = "BRL",
                dueDate = due,
                categoryId = ExpenseCategoryId
            });
            confirm.StatusCode.Should().Be(HttpStatusCode.Created);
            var expense = (await confirm.ReadEnvelopeAsync<CurrencyTransactionData>()).Data!;

            var again = await NewChargeAsync(user, "USD", amount, due.AddDays(1));

            again.PossibleDuplicateTransactionId.Should().Be(expense.TransactionId);
        }

        // ---------- Helpers ----------

        private static decimal NewAmount() => Interlocked.Increment(ref _amountSeed) + 0.37m;

        private static DateTime DueIn(int days) => DateTime.UtcNow.Date.AddDays(days);

        // Sobe um documento, define o que o extrator lê, processa e devolve a conta pendente pela listagem da API
        private async Task<ChargeCurrencyData> NewChargeAsync(HttpClient user, string? currency, decimal amount, DateTime due)
        {
            var marker = $"M{Guid.NewGuid():N}";
            Extractor.Returns(marker, new ChargeExtractionResult
            {
                IsCharge = true,
                Issuer = "Loja Exterior SA",
                Description = marker,
                Amount = amount,
                Currency = currency,
                DueDate = due,
                SuggestedCategoryId = ExpenseCategoryId
            });

            var content = new MultipartFormDataContent();
            var file = new ByteArrayContent(Encoding.ASCII.GetBytes($"%PDF-1.4\n% {marker}\n"));
            file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
            content.Add(file, "file", "conta.pdf");
            var upload = await user.PostAsync("/api/charge/upload", content);
            upload.StatusCode.Should().Be(HttpStatusCode.Accepted);
            var documentId = (await upload.ReadEnvelopeAsync<UploadData>()).Data!.DocumentId;

            using (var scope = _api.Factory.Services.CreateScope())
            {
                var processor = scope.ServiceProvider.GetRequiredService<ChargeDocumentProcessor>();
                var processed = 0;
                while (await processor.ProcessNextAsync(CancellationToken.None))
                    (++processed).Should().BeLessThan(500, because: "o processamento deve esgotar a fila");
            }

            var response = await user.GetAsync("/api/charge?PageSize=100");
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            return (await response.ReadEnvelopeAsync<CurrencyPagedData<ChargeCurrencyData>>()).Data!.Items.Single(c => c.DocumentId == documentId);
        }

        private static async Task<ChargeCurrencyData> GetChargeAsync(HttpClient user, int chargeId)
        {
            var response = await user.GetAsync($"/api/charge/{chargeId}");
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            return (await response.ReadEnvelopeAsync<ChargeCurrencyData>()).Data!;
        }

        private sealed record UploadData(int DocumentId);

        private sealed record DuplicateCheckData(List<DuplicateMatchData> Matches);

        private sealed record DuplicateMatchData(string Kind, int Id);

        private sealed record ChargeCurrencyData(
            int ChargeId, int DocumentId, string Currency, decimal? Amount, decimal? ConvertedAmount, string? UserCurrency,
            int? PossibleDuplicateTransactionId, int? PossibleDuplicateChargeId, string Status);
    }
}
