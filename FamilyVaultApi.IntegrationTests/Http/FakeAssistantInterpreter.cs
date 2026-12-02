using FamilyVaultApi.Models.Internal;
using FamilyVaultApi.Services.IService;

namespace FamilyVaultApi.IntegrationTests.Http
{
    // Intérprete falso do cadastro por voz: o teste define a resposta (ou o erro); nenhuma chamada real à IA
    public class FakeAssistantInterpreter : IAssistantInterpreter
    {
        private readonly object _lock = new();

        public Func<AssistantInterpretationInput, AssistantInterpretation> Handler { get; set; } = _ => new AssistantInterpretation();
        public List<AssistantInterpretationInput> Calls { get; } = new();

        public int CallCount
        {
            get { lock (_lock) return Calls.Count; }
        }

        public AssistantInterpretationInput LastCall
        {
            get { lock (_lock) return Calls.Last(); }
        }

        public void Returns(params AssistantProposal[] items) =>
            Handler = _ => new AssistantInterpretation { Items = items };

        public void Throws(Exception exception) => Handler = _ => throw exception;

        public Task<AssistantInterpretation> InterpretAsync(AssistantInterpretationInput input, CancellationToken cancellationToken)
        {
            lock (_lock) Calls.Add(input);
            return Task.FromResult(Handler(input));
        }
    }
}
