using FamilyVaultApi.Models.Internal.Enums;
using FamilyVaultApi.Services.Service;
using FluentAssertions;

namespace FamilyVaultApi.UnitTests.Services
{
    // Calculador puro das datas da recorrência. Calendário de referência (2026): 1/1 quinta, 1/5 sexta,
    // Páscoa em 5/4 (Sexta-feira Santa 3/4); 2025: Páscoa 20/4 (Sexta-feira Santa 18/4, Tiradentes na segunda 21/4);
    // 2016: Páscoa 27/3 (Sexta-feira Santa 25/3).
    public class RecurringDateCalculatorTests
    {
        private static DateOnly D(int y, int m, int d) => new(y, m, d);

        // ── FixedDay ─────────────────────────────────────────────────────────

        [Theory]
        [InlineData(2026, 2, 31, 28)]  // fevereiro comum
        [InlineData(2026, 2, 29, 28)]
        [InlineData(2026, 4, 31, 30)]  // abril tem 30
        [InlineData(2026, 4, 30, 30)]
        [InlineData(2026, 1, 31, 31)]
        [InlineData(2026, 12, 15, 15)]
        [InlineData(2026, 3, 1, 1)]
        public void DateInMonth_FixedDay_ShouldClampToTheLastDayOfTheMonth(int year, int month, int dayValue, int expectedDay)
        {
            var date = RecurringDateCalculator.DateInMonth(DayRule.FixedDay, dayValue, year, month);

            date.Should().Be(D(year, month, expectedDay));
        }

        [Theory]
        [InlineData(2024, 2, 31, 29)] // bissexto
        [InlineData(2024, 2, 29, 29)]
        [InlineData(2028, 2, 30, 29)]
        [InlineData(2100, 2, 29, 28)] // 2100 não é bissexto
        [InlineData(2000, 2, 29, 29)] // 2000 é
        public void DateInMonth_FixedDay_InLeapYears_ShouldUseFebruary29OnlyWhenItExists(int year, int month, int dayValue, int expectedDay)
        {
            RecurringDateCalculator.DateInMonth(DayRule.FixedDay, dayValue, year, month).Should().Be(D(year, month, expectedDay));
        }

        // ── BusinessDay ──────────────────────────────────────────────────────

        [Fact]
        public void DateInMonth_BusinessDay_WhenFirstOfJanuaryIsAHoliday_ShouldSkipIt()
        {
            // 1/1/2026 é quinta e feriado: o 1º dia útil é sexta, 2/1
            RecurringDateCalculator.DateInMonth(DayRule.BusinessDay, 1, 2026, 1).Should().Be(D(2026, 1, 2));
        }

        [Fact]
        public void DateInMonth_BusinessDay_FifthInMayWithMay1Holiday_ShouldSkipIt()
        {
            // 1/5/2026 é sexta e feriado; úteis: 4, 5, 6, 7, 8
            RecurringDateCalculator.DateInMonth(DayRule.BusinessDay, 5, 2026, 5).Should().Be(D(2026, 5, 8));
        }

        [Fact]
        public void DateInMonth_BusinessDay_FifthInAprilWithGoodFridayOnApril3_ShouldSkipIt()
        {
            // Páscoa 5/4/2026 -> Sexta-feira Santa 3/4; úteis: 1, 2, 6, 7, 8
            RecurringDateCalculator.DateInMonth(DayRule.BusinessDay, 5, 2026, 4).Should().Be(D(2026, 4, 8));
        }

        [Fact]
        public void DateInMonth_BusinessDay_InAprilWithEasterOnApril20_ShouldSkipGoodFridayAndTiradentes()
        {
            // 2025: 18/4 (Sexta-feira Santa) e 21/4 (Tiradentes) não contam; 14º útil = terça 22/4
            RecurringDateCalculator.DateInMonth(DayRule.BusinessDay, 14, 2025, 4).Should().Be(D(2025, 4, 22));
        }

        [Fact]
        public void DateInMonth_BusinessDay_InMarchWithEasterInMarch_ShouldSkipGoodFriday()
        {
            // 2016: Páscoa 27/3, Sexta-feira Santa 25/3. Úteis: 1-4 (4), 7-11 (9), 14-18 (14), 21-24 (18), 28 (19), 29 (20)
            RecurringDateCalculator.DateInMonth(DayRule.BusinessDay, 19, 2016, 3).Should().Be(D(2016, 3, 28));
            RecurringDateCalculator.DateInMonth(DayRule.BusinessDay, 20, 2016, 3).Should().Be(D(2016, 3, 29));
        }

        [Theory]
        [InlineData(2026, 4, 3)]
        [InlineData(2025, 4, 18)]
        [InlineData(2016, 3, 25)]
        [InlineData(2024, 3, 29)]
        [InlineData(2027, 3, 26)]
        public void DateInMonth_BusinessDay_ShouldNeverLandOnGoodFriday(int year, int month, int goodFridayDay)
        {
            var results = Enumerable.Range(1, 20).Select(n => RecurringDateCalculator.DateInMonth(DayRule.BusinessDay, n, year, month));

            results.Should().NotContain(D(year, month, goodFridayDay));
        }

        [Fact]
        public void DateInMonth_BusinessDay_CarnivalAndCorpusChristiCountAsBusinessDays()
        {
            // Carnaval 2026: terça 17/2 (úteis de fevereiro: 2-6, 9-13, 16-20 -> o 12º é terça 17/2)
            RecurringDateCalculator.DateInMonth(DayRule.BusinessDay, 12, 2026, 2).Should().Be(D(2026, 2, 17));
            // Corpus Christi 2026: quinta 4/6 (1º útil de junho é segunda 1/6; o 4º é quinta 4/6)
            RecurringDateCalculator.DateInMonth(DayRule.BusinessDay, 4, 2026, 6).Should().Be(D(2026, 6, 4));
        }

        [Fact]
        public void DateInMonth_BusinessDay_WhenNExceedsTheBusinessDays_ShouldUseTheLastBusinessDay()
        {
            // Novembro/2026 tem 19 úteis (2/11 e 20/11 são feriados; 15/11 cai no domingo); o 20º vira o último, 30/11
            RecurringDateCalculator.DateInMonth(DayRule.BusinessDay, 20, 2026, 11).Should().Be(D(2026, 11, 30));
            RecurringDateCalculator.DateInMonth(DayRule.BusinessDay, 19, 2026, 11).Should().Be(D(2026, 11, 30));
        }

        [Fact]
        public void DateInMonth_BusinessDay_TwentiethInDecemberWithDecember25Holiday_ShouldSkipIt()
        {
            // Dezembro/2026: úteis 1-4, 7-11, 14-18, 21-24 (18), 25 é feriado, 28 (19), 29 (20)
            RecurringDateCalculator.DateInMonth(DayRule.BusinessDay, 20, 2026, 12).Should().Be(D(2026, 12, 29));
        }

        [Theory]
        [InlineData(2026, 9, 7)]   // 7/9 segunda
        [InlineData(2026, 10, 12)] // 12/10 segunda
        public void DateInMonth_BusinessDay_WithNationalHolidayOnAWeekday_ShouldNeverReturnIt(int year, int month, int holidayDay)
        {
            var all = Enumerable.Range(1, 20).Select(n => RecurringDateCalculator.DateInMonth(DayRule.BusinessDay, n, year, month)).ToList();

            all.Should().NotContain(D(year, month, holidayDay));
        }

        // ── Próxima ocorrência ───────────────────────────────────────────────

        [Fact]
        public void NextOnOrAfter_WhenThisMonthsDateIsToday_ShouldReturnToday()
        {
            RecurringDateCalculator.NextOnOrAfter(DayRule.FixedDay, 5, D(2026, 12, 5)).Should().Be(D(2026, 12, 5));
        }

        [Fact]
        public void NextOnOrAfter_WhenThisMonthsDateAlreadyPassed_ShouldReturnNextMonth()
        {
            RecurringDateCalculator.NextOnOrAfter(DayRule.FixedDay, 1, D(2026, 12, 2)).Should().Be(D(2027, 1, 1));
        }

        [Fact]
        public void NextOnOrAfter_AcrossShortMonths_ShouldKeepClampingFromTheOriginalDay()
        {
            // 31 em 1/2 -> 28/2; no mês seguinte volta ao 31
            var feb = RecurringDateCalculator.NextOnOrAfter(DayRule.FixedDay, 31, D(2026, 2, 1));
            var mar = RecurringDateCalculator.NextOnOrAfter(DayRule.FixedDay, 31, feb.AddDays(1));

            feb.Should().Be(D(2026, 2, 28));
            mar.Should().Be(D(2026, 3, 31));
        }

        [Fact]
        public void NextOnOrAfter_BusinessDay_WhenThisMonthsDateAlreadyPassed_ShouldReturnNextMonthsBusinessDay()
        {
            // 5º útil de maio/2026 = 8/5; a partir de 9/5 o próximo é o 5º útil de junho (1/6 segunda -> 5/6)
            RecurringDateCalculator.NextOnOrAfter(DayRule.BusinessDay, 5, D(2026, 5, 9)).Should().Be(D(2026, 6, 5));
        }
    }
}
