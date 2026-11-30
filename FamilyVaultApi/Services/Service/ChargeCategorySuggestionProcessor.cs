using FamilyVaultApi.Repositories.IRepository;
using FamilyVaultApi.Models.Internal;
using FamilyVaultApi.Services.IService;

namespace FamilyVaultApi.Services.Service
{
    // Contas pendentes sem categoria sugerida voltam à IA quando o usuário cria ou altera uma categoria de despesa
    // (a marca vem do CategoryRepository). Só o texto já lido vai para a IA, nunca o documento. A marca sai sempre,
    // com ou sem sugestão e também em falha da IA: um erro persistente não pode gerar uma chamada paga a cada tick.
    public class ChargeCategorySuggestionProcessor
    {
        public const int MaxChargesPerCall = 50;

        private readonly IChargeRepository _repository;
        private readonly IChargeExtractor _extractor;
        private readonly ILogger<ChargeCategorySuggestionProcessor> _logger;

        public ChargeCategorySuggestionProcessor(IChargeRepository repository, IChargeExtractor extractor, ILogger<ChargeCategorySuggestionProcessor> logger)
        {
            _repository = repository;
            _extractor = extractor;
            _logger = logger;
        }

        // false = nada marcado
        public async Task<bool> ProcessNextAsync(CancellationToken cancellationToken)
        {
            var userId = await _repository.GetNextUserNeedingCategorySuggestionAsync();
            if (userId == null)
                return false;

            var charges = await _repository.GetChargesNeedingCategorySuggestionAsync(userId, MaxChargesPerCall);
            if (charges.Count == 0)
                return false;

            var accepted = new Dictionary<int, int>();
            var categories = await _repository.GetExpenseCategoriesAsync(userId);
            if (categories.Count > 0)
            {
                try
                {
                    var suggestions = await _extractor.SuggestCategoriesAsync(new ChargeCategorySuggestionInput
                    {
                        Charges = charges,
                        ExpenseCategories = categories
                    }, cancellationToken);

                    var chargeIds = charges.Select(c => c.ChargeId).ToHashSet();
                    var categoryIds = categories.Select(c => c.Id).ToHashSet();
                    foreach (var (chargeId, categoryId) in suggestions)
                    {
                        // Nunca uma conta que não foi enviada nem uma categoria fora da lista do usuário
                        if (chargeIds.Contains(chargeId) && categoryId is int id && categoryIds.Contains(id))
                            accepted[chargeId] = id;
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogWarning(ex, "Falha ao sugerir a categoria de {Count} contas pendentes.", charges.Count);
                }
            }

            await _repository.ApplyCategorySuggestionsAsync(charges.Select(c => c.ChargeId).ToList(), accepted);
            return true;
        }
    }
}
