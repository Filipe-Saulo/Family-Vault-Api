using System.Globalization;
using System.Runtime.CompilerServices;

namespace FamilyVaultApi.Resources
{
    // Fora de uma requisição (worker do Gmail, serviços de fundo) não há Accept-Language: o texto sai em português,
    // não no idioma do servidor. Dentro da requisição o UseRequestLocalization define a cultura da thread e prevalece.
    internal static class DefaultUICulture
    {
        [ModuleInitializer]
        internal static void Apply()
        {
            try
            {
                CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.GetCultureInfo("pt-BR");
            }
            catch (CultureNotFoundException)
            {
                // Globalização invariante (sem ICU): o resx neutro já é o português
            }
        }
    }
}
