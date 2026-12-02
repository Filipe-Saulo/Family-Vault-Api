using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace FamilyVaultApi.IntegrationTests.Http
{
    // A URL que o teste não esperava (fora dos três formatos da Frankfurter) lança isto: não é capturada pelo
    // código de produção (que só engole falha de rede/JSON), então o teste falha alto e nunca vai à internet.
    public class UnexpectedFrankfurterRequestException : Exception
    {
        public UnexpectedFrankfurterRequestException(string url) : base($"URL inesperada na fonte de cotações: {url}") { }
    }

    // Frankfurter falsa: publica a série configurada (base EUR) e imita o servidor real: dia sem publicação responde
    // a última publicada antes dele; antes do início da série, 404; "Down" simula fonte fora do ar.
    public class FakeFrankfurterHandler : HttpMessageHandler
    {
        public static readonly DateTime SeriesStart = new(1999, 1, 4);

        private static readonly Regex DayUrl = new(@"^(\d{4}-\d{2}-\d{2})\?from=EUR$", RegexOptions.Compiled);
        private static readonly Regex RangeUrl = new(@"^(\d{4}-\d{2}-\d{2})\.\.(\d{4}-\d{2}-\d{2})\?from=EUR$", RegexOptions.Compiled);
        private const string LatestUrl = "latest?from=EUR";

        private readonly SortedDictionary<DateTime, Dictionary<string, decimal>> _series = new();

        private readonly object _lock = new();
        private readonly List<string> _requests = new();

        public List<string> Requests { get { lock (_lock) return _requests.ToList(); } }

        // Volta ao estado inicial entre cenários (fonte no ar e sem série)
        public void Reset()
        {
            lock (_lock)
            {
                _requests.Clear();
                _series.Clear();
                Down = false;
                ForcedStatus = null;
                ForcedBody = null;
                TimesOut = false;
            }
        }

        // Fonte fora do ar (HttpRequestException)
        public bool Down { get; set; }

        // Resposta fixa que ignora a série (ex.: 500, ou corpo que não é JSON)
        public HttpStatusCode? ForcedStatus { get; set; }
        public string? ForcedBody { get; set; }

        // Timeout do HttpClient chega como TaskCanceledException sem cancelamento do chamador
        public bool TimesOut { get; set; }

        public FakeFrankfurterHandler Publish(DateTime date, params (string Currency, decimal Rate)[] rates)
        {
            lock (_lock) _series[date.Date] = rates.ToDictionary(r => r.Currency, r => r.Rate);
            return this;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri ?? throw new UnexpectedFrankfurterRequestException("(sem URL)");
            var path = (uri.IsAbsoluteUri ? uri.PathAndQuery : uri.OriginalString).TrimStart('/');
            if (path.StartsWith("v1/")) path = path[3..]; // a base é .../v1/
            lock (_lock) _requests.Add(path);

            if (request.Method != HttpMethod.Get)
                throw new UnexpectedFrankfurterRequestException($"{request.Method} {path}");

            var day = DayUrl.Match(path);
            var range = RangeUrl.Match(path);
            if (!day.Success && !range.Success && path != LatestUrl)
                throw new UnexpectedFrankfurterRequestException(path);

            if (Down)
                throw new HttpRequestException("Fonte fora do ar (simulada).");
            if (TimesOut)
                throw new TaskCanceledException("Timeout (simulado).");
            if (ForcedStatus is { } status)
                return Task.FromResult(Respond(status, ForcedBody ?? "{}"));
            if (ForcedBody != null)
                return Task.FromResult(Respond(HttpStatusCode.OK, ForcedBody));

            if (day.Success)
                return Task.FromResult(OneDay(ParseDate(day.Groups[1].Value)));
            if (range.Success)
                return Task.FromResult(Range(ParseDate(range.Groups[1].Value), ParseDate(range.Groups[2].Value)));

            return Task.FromResult(_series.Count == 0 ? NotFound() : Day(_series.Keys.Max()));
        }

        private HttpResponseMessage OneDay(DateTime requested)
        {
            if (requested < SeriesStart)
                return NotFound();

            var published = _series.Keys.Where(d => d <= requested).DefaultIfEmpty().Max();
            return published == default ? NotFound() : Day(published);
        }

        private HttpResponseMessage Day(DateTime published) =>
            Respond(HttpStatusCode.OK,
                $"{{\"amount\":1.0,\"base\":\"EUR\",\"date\":\"{published:yyyy-MM-dd}\",\"rates\":{Rates(_series[published])}}}");

        private HttpResponseMessage Range(DateTime start, DateTime end)
        {
            var days = _series.Where(d => d.Key >= start && d.Key <= end).ToList();
            if (days.Count == 0)
                return NotFound();

            var body = string.Join(",", days.Select(d => $"\"{d.Key:yyyy-MM-dd}\":{Rates(d.Value)}"));
            return Respond(HttpStatusCode.OK,
                $"{{\"amount\":1.0,\"base\":\"EUR\",\"start_date\":\"{days.First().Key:yyyy-MM-dd}\",\"end_date\":\"{days.Last().Key:yyyy-MM-dd}\",\"rates\":{{{body}}}}}");
        }

        private static string Rates(Dictionary<string, decimal> rates) =>
            "{" + string.Join(",", rates.Select(r => $"\"{r.Key}\":{r.Value.ToString(CultureInfo.InvariantCulture)}")) + "}";

        private static HttpResponseMessage NotFound() => Respond(HttpStatusCode.NotFound, "{\"message\":\"not found\"}");

        private static HttpResponseMessage Respond(HttpStatusCode status, string body) =>
            new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

        private static DateTime ParseDate(string value) => DateTime.ParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture);
    }
}
