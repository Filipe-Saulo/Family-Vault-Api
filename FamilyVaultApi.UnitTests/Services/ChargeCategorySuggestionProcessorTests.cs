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
        private IReadOnlyDictionary<int, ChargeCategorySuggestion>? _applied;

        public ChargeCategorySuggestionProcessorTests()
        {
            _processor = new ChargeCategorySuggestionProcessor(_repository.Object, _extractor.Object,
                NullLogger<ChargeCategorySuggestionProcessor>.Instance);

            _repository.Setup(r => r.GetNextUserNeedingCategorySuggestionAsync()).ReturnsAsync(UserId);
            _repository.Setup(r => r.GetChargesNeedingCategorySuggestionAsync(UserId, ChargeCategorySuggestionProcessor.MaxChargesPerCall))
                .ReturnsAsync(Charges);
            _repository.Setup(r => r.GetExpenseCategoriesAsync(UserId)).ReturnsAsync(Categories);
            _repository.Setup(r => r.ApplyCategorySuggestionsAsync(It.IsAny<IReadOnlyCollection<int>>(), It.IsAny<IReadOnlyDictionary<int, ChargeCategorySuggestion>>()))
                .Callback((IReadOnlyCollection<int> ids, IReadOnlyDictionary<int, ChargeCategorySuggestion> applied) => { _clearedIds = ids; _applied = applied; })
                .Returns(Task.CompletedTask);
        }

        private static ChargeCategorySuggestion Id(int? id) => new(id, null, null);

        private static ChargeCategorySuggestion NewName(string pt, string? en = null) => new(null, pt, en);

        private void SetupSuggestions(Dictionary<int, ChargeCategorySuggestion> suggestions) =>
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
                .ReturnsAsync(new Dictionary<int, ChargeCategorySuggestion> { [10] = Id(3), [11] = Id(null) });

            var result = await _processor.ProcessNextAsync(CancellationToken.None);

            result.Should().BeTrue();
            sent!.Charges.Should().BeEquivalentTo(Charges);
            sent.ExpenseCategories.Should().BeEquivalentTo(Categories);
            _applied.Should().BeEquivalentTo(new Dictionary<int, ChargeCategorySuggestion> { [10] = Id(3) });
            _clearedIds.Should().BeEquivalentTo([10, 11]);
        }

        [Fact]
        public async Task ProcessNextAsync_WhenAiReturnsUnknownChargeOrCategory_ShouldIgnoreThem()
        {
            SetupSuggestions(new Dictionary<int, ChargeCategorySuggestion> { [10] = Id(99), [11] = Id(2), [12] = Id(2) });

            await _processor.ProcessNextAsync(CancellationToken.None);

            _applied.Should().BeEquivalentTo(new Dictionary<int, ChargeCategorySuggestion> { [11] = Id(2) });
            _clearedIds.Should().BeEquivalentTo([10, 11]);
        }

        [Fact]
        public async Task ProcessNextAsync_WhenUserHasNoExpenseCategory_ShouldStillAskTheAiAndKeepTheNewName()
        {
            _repository.Setup(r => r.GetExpenseCategoriesAsync(UserId)).ReturnsAsync([]);
            SetupSuggestions(new Dictionary<int, ChargeCategorySuggestion> { [10] = NewName("Internet", "Internet") });

            var result = await _processor.ProcessNextAsync(CancellationToken.None);

            result.Should().BeTrue();
            _applied.Should().BeEquivalentTo(new Dictionary<int, ChargeCategorySuggestion> { [10] = NewName("Internet", "Internet") });
            _clearedIds.Should().BeEquivalentTo([10, 11]);
        }

        [Fact]
        public async Task ProcessNextAsync_WhenAiSuggestsNewName_ShouldApplyTheNamesInBothLanguages()
        {
            SetupSuggestions(new Dictionary<int, ChargeCategorySuggestion> { [10] = NewName("Academia", "Gym") });

            await _processor.ProcessNextAsync(CancellationToken.None);

            _applied.Should().BeEquivalentTo(new Dictionary<int, ChargeCategorySuggestion> { [10] = NewName("Academia", "Gym") });
            _clearedIds.Should().BeEquivalentTo([10, 11]);
        }

        [Fact]
        public async Task ProcessNextAsync_WhenNewNameEqualsExistingCategory_ShouldConvertToTheCategoryId()
        {
            SetupSuggestions(new Dictionary<int, ChargeCategorySuggestion> { [10] = NewName("  internet  "), [11] = NewName("x", "MORADIA") });

            await _processor.ProcessNextAsync(CancellationToken.None);

            _applied.Should().BeEquivalentTo(new Dictionary<int, ChargeCategorySuggestion>
            {
                [10] = Id(3),
                [11] = Id(2)
            });
        }

        [Fact]
        public async Task ProcessNextAsync_WhenNewNameIsBlankOrTooLong_ShouldNotApplyBlankNorExceed255()
        {
            SetupSuggestions(new Dictionary<int, ChargeCategorySuggestion>
            {
                [10] = new(null, "   ", null),
                [11] = NewName(new string('a', 400))
            });

            await _processor.ProcessNextAsync(CancellationToken.None);

            _applied.Should().NotContainKey(10);
            if (_applied!.TryGetValue(11, out var applied))
                (applied.NewNamePt?.Length ?? 0).Should().BeLessThanOrEqualTo(255);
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
