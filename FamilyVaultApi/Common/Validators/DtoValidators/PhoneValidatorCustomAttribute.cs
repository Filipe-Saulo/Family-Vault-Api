using FamilyVaultApi.Resources;
using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;

namespace FamilyVaultApi.Common.Validators.DtoValidators
{
    public class PhoneValidatorCustomAttribute : ValidationAttribute
    {
        private static readonly Regex ShapeRegex = new(@"^[\d+()\-\s]{8,17}$", RegexOptions.Compiled);

        // A instância do atributo é compartilhada entre requisições: a mensagem é lida a cada validação,
        // no idioma da requisição, e não fixada no construtor.
        public override string FormatErrorMessage(string name) => Messages.PhoneNumberInvalid;

        public override bool IsValid(object? value)
        {
            if (value == null || string.IsNullOrWhiteSpace(value.ToString()))
                return true;

            return ShapeRegex.IsMatch(value.ToString()!);
        }
    }
}
