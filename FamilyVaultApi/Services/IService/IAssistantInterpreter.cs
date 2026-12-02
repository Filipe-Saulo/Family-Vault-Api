using FamilyVaultApi.Models.Internal;

namespace FamilyVaultApi.Services.IService
{
    // Só interpreta a fala em propostas (IA); não grava nada e não valida o que propõe (isso é do AssistantService).
    // Sem Ai:ApiKey não há implementação registrada.
    public interface IAssistantInterpreter
    {
        Task<AssistantInterpretation> InterpretAsync(AssistantInterpretationInput input, CancellationToken cancellationToken);
    }
}
