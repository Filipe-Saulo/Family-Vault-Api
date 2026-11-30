using FamilyVaultApi.Models.Internal;
using FamilyVaultApi.Repositories.IRepository;
using FamilyVaultApi.Services.IService;
using FamilyVaultApi.Services.Service;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace FamilyVaultApi.UnitTests.Services
{
    public class ChargeCategorySuggestionProcessorTests
    {
        private const string UserId = "user-1";

        private static readonly List<ChargeCategoryOption> Categories = [new(2, "Moradia"), new(3, "Internet")];
        private static readonly List<ChargeSuggestionItem> Charges =
            [new(10, "Nio", "Internet Nio Fibra", 79.9m), new(11, "Vivo", "Conta de celular", 55.58m)];

        private readonly Mock<IChargeRepository> _repository = new();
        private readonly Mock<IChargeExtractor> _extractor = new();
        private readonly ChargeCategorySuggestionProcessor _processor;

        private IReadOnlyCollection<int>? _clearedIds;
        private IReadOnlyDictionary<int, int>? _applied;

        public ChargeCategorySuggestionProcessorTests()
        {
            _processor = new ChargeCategorySuggestionProcessor(_repository.Object, _extractor.Object,
                NullLogger<ChargeCategorySuggestionProcessor>.Instance);

            _repository.Setup(r => r.GetNextUserNeedingCategorySuggestionAsync()).ReturnsAsync(UserId);
            _repository.Setup(r => r.GetChargesNeedingCategorySuggestionAsync(UserId, ChargeCategorySuggestionProcessor.MaxChargesPerCall))
                .ReturnsAsync(Charges);
            _repository.Setup(r => r.GetExpenseCategoriesAsync(UserId)).ReturnsAsync(Categories);
            _repository.Setup(r => r.ApplyCategorySuggestionsAsync(It.IsAny<IReadOnlyCollection<int>>(), It.IsAny<IReadOnlyDictionary<int, int>>()))
                .Callback((IReadOnlyCollection<int> ids, IReadOnlyDictionary<int, int> applied) => { _clearedIds = ids; _applied = applied; })
                .Returns(Task.CompletedTask);
        }

        private void SetupSuggestions(Dictionary<int, int?> suggestions) =>
            _extractor.Setup(e => e.SuggestCategoriesAsync(It.IsAny<ChargeCategorySuggestionInput>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(suggestions);

        [Fact]
        public async Task ProcessNextAsync_WhenNothingIsMarked_ShouldReturnFalseWithoutCallingTheAi()
        {
            _repository.Setup(r => r.GetNextUserNeedingCategorySuggestionAsync()).ReturnsAsync((string?)null);

            var result = await _processor.ProcessNextAsync(CancellationToken.None);

            result.Should().BeFalse();
            _extractor.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task ProcessNextAsync_WhenAiSuggests_ShouldSendTheChargesAndCategoriesAndApplyAndClearAll()
        {
            ChargeCategorySuggestionInput? sent = null;
            _extractor.Setup(e => e.SuggestCategoriesAsync(It.IsAny<ChargeCategorySuggestionInput>(), It.IsAny<CancellationToken>()))
                .Callback((ChargeCategorySuggestionInput input, CancellationToken _) => sent = input)
                .ReturnsAsync(new Dictionary<int, int?> { [10] = 3, [11] = null });

            var result = await _processor.ProcessNextAsync(CancellationToken.None);

            result.Should().BeTrue();
            sent!.Charges.Should().BeEquivalentTo(Charges);
            sent.ExpenseCategories.Should().BeEquivalentTo(Categories);
            _applied.Should().BeEquivalentTo(new Dictionary<int, int> { [10] = 3 });
            _clearedIds.Should().BeEquivalentTo([10, 11]);
        }

        [Fact]
        public async Task ProcessNextAsync_WhenAiReturnsUnknownChargeOrCategory_ShouldIgnoreThem()
        {
            SetupSuggestions(new Dictionary<int, int?> { [10] = 99, [11] = 2, [12] = 2 });

            await _processor.ProcessNextAsync(CancellationToken.None);

            _applied.Should().BeEquivalentTo(new Dictionary<int, int> { [11] = 2 });
            _clearedIds.Should().BeEquivalentTo([10, 11]);
        }

        [Fact]
        public async Task ProcessNextAsync_WhenUserHasNoExpenseCategory_ShouldClearWithoutCallingTheAi()
        {
            _repository.Setup(r => r.GetExpenseCategoriesAsync(UserId)).ReturnsAsync([]);

            var result = await _processor.ProcessNextAsync(CancellationToken.None);

            result.Should().BeTrue();
            _extractor.VerifyNoOtherCalls();
            _applied.Should().BeEmpty();
            _clearedIds.Should().BeEquivalentTo([10, 11]);
        }

        [Fact]
        public async Task ProcessNextAsync_WhenAiFails_ShouldStillClearSoItIsNotCalledEveryTick()
        {
            _extractor.Setup(e => e.SuggestCategoriesAsync(It.IsAny<ChargeCategorySuggestionInput>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(new TimeoutException());

            var result = await _processor.ProcessNextAsync(CancellationToken.None);

            result.Should().BeTrue();
            _applied.Should().BeEmpty();
            _clearedIds.Should().BeEquivalentTo([10, 11]);
        }

        [Fact]
        public async Task ProcessNextAsync_WhenCancelled_ShouldKeepTheMarkForTheNextRun()
        {
            _extractor.Setup(e => e.SuggestCategoriesAsync(It.IsAny<ChargeCategorySuggestionInput>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(new OperationCanceledException());

            Func<Task> act = () => _processor.ProcessNextAsync(CancellationToken.None);

            await act.Should().ThrowAsync<OperationCanceledException>();
            _clearedIds.Should().BeNull();
        }
    }
}
