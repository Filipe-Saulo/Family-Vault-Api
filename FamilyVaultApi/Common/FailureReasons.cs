using FamilyVaultApi.Resources;
using System.Text.RegularExpressions;

namespace FamilyVaultApi.Common
{
    // Motivos de falha de um documento (failure_reason). São GRAVADOS em português, porque a importação do Gmail
    // roda sem requisição e não há idioma a respeitar; na leitura, Localize devolve o texto no idioma da
    // requisição quando o gravado é um destes. Texto desconhecido (ou de versão anterior) passa como está.
    // O português daqui tem de ser igual ao do Messages.resx neutro.
    public static class FailureReasons
    {
        public const string Illegible = "O documento está ilegível.";
        public const string Refused = "O documento não pôde ser analisado.";
        public const string PasswordProtected = "O PDF está protegido por senha.";
        public const string PasswordExpired = "O prazo para informar a senha terminou.";
        public const string GenericFailure = "Não foi possível processar o documento.";
        public const string EmailGone = "O e-mail não está mais disponível no Gmail.";

        private static readonly Regex PdfTooLargePattern = new(@"^O PDF excede o tamanho máximo de (\d+) MB\.$", RegexOptions.Compiled);

        private static readonly Dictionary<string, Func<string>> Known = new()
        {
            [Illegible] = () => Messages.ReasonIllegible,
            [Refused] = () => Messages.ReasonRefused,
            [PasswordProtected] = () => Messages.ReasonPasswordProtected,
            [PasswordExpired] = () => Messages.ReasonPasswordExpired,
            [GenericFailure] = () => Messages.ReasonGenericFailure,
            [EmailGone] = () => Messages.EmailNoLongerAvailable
        };

        // Texto gravado do PDF grande demais (o limite varia com a configuração)
        public static string PdfTooLarge(long megabytes) => $"O PDF excede o tamanho máximo de {megabytes} MB.";

        public static string? Localize(string? stored)
        {
            if (string.IsNullOrEmpty(stored))
                return stored;

            if (Known.TryGetValue(stored, out var translate))
                return translate();

            var match = PdfTooLargePattern.Match(stored);
            return match.Success ? Messages.ReasonPdfTooLarge(match.Groups[1].Value) : stored;
        }
    }
}
