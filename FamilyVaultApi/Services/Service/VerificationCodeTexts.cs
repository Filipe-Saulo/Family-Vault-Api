using FamilyVaultApi.Models.Internal.Enums;
using FamilyVaultApi.Resources;

namespace FamilyVaultApi.Services.Service
{
    // Textos do código de verificação, compartilhados pelos senders de SMS e de e-mail.
    // Saem no idioma da requisição que pediu o código: o VerificationCodeDispatcher entrega com a CurrentUICulture dela.
    public static class VerificationCodeTexts
    {
        public static string Body(VerificationPurpose purpose, string code) => purpose switch
        {
            VerificationPurpose.Registration => Messages.VerificationBodyRegistration(code),
            _ => Messages.VerificationBodyReset(code)
        };

        public static string Subject(VerificationPurpose purpose) => purpose switch
        {
            VerificationPurpose.Registration => Messages.VerificationSubjectRegistration,
            _ => Messages.VerificationSubjectReset
        };
    }
}
