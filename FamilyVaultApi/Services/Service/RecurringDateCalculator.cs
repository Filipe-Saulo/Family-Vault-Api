using FamilyVaultApi.Models.Internal.Enums;
using System.Globalization;

namespace FamilyVaultApi.Services.Service
{
    // Datas da recorrência mensal. Puro: não toca em banco nem em relógio, exceto Today, que recebe o TimeProvider.
    public static class RecurringDateCalculator
    {
        public const int MaxFixedDay = 31;
        public const int MaxBusinessDay = 20;

        // Teto de meses procurados por NextOccurrence (períodos já gerados ou fim da recorrência encerram antes)
        private const int MaxMonthsSearched = 240;

        // Feriados nacionais de data fixa (mês, dia). Carnaval e Corpus Christi não são nacionais e contam como úteis.
        private static readonly (int Month, int Day)[] FixedHolidays =
        {
            (1, 1), (4, 21), (5, 1), (9, 7), (10, 12), (11, 2), (11, 15), (11, 20), (12, 25)
        };

        private static readonly TimeZoneInfo SaoPaulo = FindSaoPaulo();

        private static TimeZoneInfo FindSaoPaulo()
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo");
            }
            catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
            {
                // Sem o banco de fusos (imagem mínima): o Brasil não tem horário de verão desde 2019
                return TimeZoneInfo.CreateCustomTimeZone("America/Sao_Paulo", TimeSpan.FromHours(-3), "America/Sao_Paulo", "America/Sao_Paulo");
            }
        }

        // O worker roda em UTC: às 22h UTC já pode ser outro dia só em UTC, então o "hoje" é o de São Paulo
        public static DateOnly Today(TimeProvider timeProvider)
        {
            var local = TimeZoneInfo.ConvertTime(timeProvider.GetUtcNow(), SaoPaulo);
            return DateOnly.FromDateTime(local.DateTime);
        }

        // O instante UTC em que o dia de São Paulo começa (para contar "por dia" no banco, que guarda UTC)
        public static DateTime StartOfDayUtc(DateOnly day) =>
            TimeZoneInfo.ConvertTimeToUtc(day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified), SaoPaulo);

        public static bool IsValidDayValue(DayRule rule, int dayValue) => rule switch
        {
            DayRule.FixedDay => dayValue is >= 1 and <= MaxFixedDay,
            DayRule.BusinessDay => dayValue is >= 1 and <= MaxBusinessDay,
            _ => false
        };

        // YYYY-MM, o formato de recurring_occurrences.period
        public static string Period(DateOnly date) =>
            date.ToString("yyyy-MM", CultureInfo.InvariantCulture);

        // A data da recorrência no mês: dia fixo (mês curto usa o último dia) ou N-ésimo dia útil (N maior que os
        // úteis do mês: o último)
        public static DateOnly DateInMonth(DayRule rule, int dayValue, int year, int month)
        {
            var daysInMonth = DateTime.DaysInMonth(year, month);

            if (rule == DayRule.FixedDay)
                return new DateOnly(year, month, Math.Min(dayValue, daysInMonth));

            var count = 0;
            var last = new DateOnly(year, month, 1);
            for (var day = 1; day <= daysInMonth; day++)
            {
                var date = new DateOnly(year, month, day);
                if (!IsBusinessDay(date))
                    continue;

                last = date;
                if (++count == dayValue)
                    return date;
            }

            return last;
        }

        // A data do mês seguinte ao da data informada
        public static DateOnly DateInNextMonth(DayRule rule, int dayValue, DateOnly date)
        {
            var next = new DateOnly(date.Year, date.Month, 1).AddMonths(1);
            return DateInMonth(rule, dayValue, next.Year, next.Month);
        }

        // Primeira data da regra >= from (hoje conta); a do mês de from se ainda não passou, senão a do mês seguinte
        public static DateOnly NextOnOrAfter(DayRule rule, int dayValue, DateOnly from) =>
            NextOccurrence(rule, dayValue, from)!.Value;

        // Primeira data da regra >= from cujo período não está em isTaken. Nula se passar do endDate.
        public static DateOnly? NextOccurrence(DayRule rule, int dayValue, DateOnly from, DateOnly? endDate = null, Func<string, bool>? isTaken = null)
        {
            var month = new DateOnly(from.Year, from.Month, 1);

            for (var i = 0; i < MaxMonthsSearched; i++, month = month.AddMonths(1))
            {
                var date = DateInMonth(rule, dayValue, month.Year, month.Month);
                if (date < from)
                    continue;
                if (endDate.HasValue && date > endDate.Value)
                    return null;
                if (isTaken != null && isTaken(Period(date)))
                    continue;

                return date;
            }

            return null;
        }

        // Dia útil: segunda a sexta que não é feriado nacional
        public static bool IsBusinessDay(DateOnly date) =>
            date.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) && !IsNationalHoliday(date);

        // Feriados nacionais de data fixa e a Sexta-feira Santa (Páscoa menos 2 dias)
        public static bool IsNationalHoliday(DateOnly date) =>
            FixedHolidays.Contains((date.Month, date.Day)) || date == EasterSunday(date.Year).AddDays(-2);

        // Domingo de Páscoa pelo algoritmo de Meeus/Jones/Butcher
        public static DateOnly EasterSunday(int year)
        {
            var a = year % 19;
            var b = year / 100;
            var c = year % 100;
            var d = b / 4;
            var e = b % 4;
            var f = (b + 8) / 25;
            var g = (b - f + 1) / 3;
            var h = (19 * a + b - d - g + 15) % 30;
            var i = c / 4;
            var k = c % 4;
            var l = (32 + 2 * e + 2 * i - h - k) % 7;
            var m = (a + 11 * h + 22 * l) / 451;
            var month = (h + l - 7 * m + 114) / 31;
            var day = (h + l - 7 * m + 114) % 31 + 1;

            return new DateOnly(year, month, day);
        }
    }
}
