using FamilyVaultApi.Resources;
using System.Net;

namespace FamilyVaultApi.Common
{
    // Textos padrão por status, no idioma da requisição (a busca roda a cada chamada, com a CurrentUICulture do momento)
    public static class StandardMessages
    {
        public static string Get(HttpStatusCode statusCode) => statusCode switch
        {
            HttpStatusCode.OK => Messages.RequestSucceeded,
            HttpStatusCode.Created => Messages.ResourceCreated,
            HttpStatusCode.Accepted => Messages.RequestAccepted,
            HttpStatusCode.NoContent => Messages.RequestSucceededNoContent,
            HttpStatusCode.BadRequest => Messages.InvalidRequest,
            HttpStatusCode.NotFound => Messages.ResourceNotFound,
            HttpStatusCode.InternalServerError => Messages.InternalServerError,
            _ => Messages.DefaultResponse
        };

        public static string NullBody => Messages.NullBody;
    }
}
