using FamilyVaultApi.Models.Internal;

namespace FamilyVaultApi.Services.IService
{
    // Interpreta o documento e devolve só os campos da conta; não decide nada nem tem ferramenta
    public interface IChargeExtractor
    {
        Task<ChargeExtractionResult> ExtractAsync(ChargeExtractionInput input, CancellationToken cancellationToken);

        // Sugere a categoria de contas já lidas, só pelo texto delas. Devolve chargeId -> categoryId (null = nenhuma serve);
        // quem valida os ids é o ChargeCategorySuggestionProcessor.
        Task<IReadOnlyDictionary<int, int?>> SuggestCategoriesAsync(ChargeCategorySuggestionInput input, CancellationToken cancellationToken);
    }
}
