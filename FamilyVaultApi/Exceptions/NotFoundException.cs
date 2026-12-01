using FamilyVaultApi.Resources;
namespace FamilyVaultApi.Exceptions
{
    public class NotFoundException : ApplicationException
    {
        public NotFoundException(string name, object key) : base(Messages.RecordNotFound(name, key))
        {

        }
    }
}
