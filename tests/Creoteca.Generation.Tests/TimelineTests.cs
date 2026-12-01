using Creoteca.Generation.Stages;
using Xunit;

namespace Creoteca.Generation.Tests;

public class TimelineTests
{
    static readonly AdFormat Format = new("before-after", "До и после", "что", "когда", "нет", "хук", "предмет", "фото", [],
    [
        new("hook"),
        new("body", "после", ["result"]),
        new("body", "второй пример", ["result", "review"], Only30: true),
        new("body", "как это работает", ["how"], Only30: true),
        new("body", "ещё шаг", ["how", "ease"], Only30: true),
        new("body", "ещё деталь", ["how", "product"], Only30: true, Optional: true),
        new("body", "доказательство", ["result", "ease", "trust", "price"]),
        new("offer"),
    ]);

    static BriefArgument A(string line, string kind, int level) => new(line, line, kind, level);

    static Brief Brief(params BriefArgument[] arguments) => new(
        MainOffer: new("Курс со скидкой до 60%", null, null),
        Avatar: new("кто", "где", "что", ["Рисуйте как художник"], "product"),
        Arguments: [.. arguments.Select((a, i) => a with { Id = $"arg-{i + 1}" })]);

    [Fact]
    public void StrongArgumentsOfTheRightKindFillTheSlotsInOrder()
    {
        var brief = Brief(
            A("Клуб с 6000+ участников", "trust", 3),
            A("Свой проект к концу курса", "result", 1),
            A("Разбор каждой работы", "how", 2),
            A("Портфолио из 10 работ", "result", 1),
            A("Каникулы до 2 месяцев", "ease", 2),
            A("Скидки до 60%", "price", 1));

        var timeline = Timeline.Build(brief, Format);

        Assert.True(timeline.Fits15);
        Assert.True(timeline.Fits30);
        Assert.Equal(["Рисуйте как художник", "Портфолио из 10 работ", "Свой проект к концу курса", "Разбор каждой работы", "Каникулы до 2 месяцев", "Клуб с 6000+ участников", "Курс со скидкой до 60%"],
            timeline.Slots.Where(s => s.Line is not null).Select(s => s.Line));
        Assert.Equal(["Рисуйте как художник", "Портфолио из 10 работ", "Клуб с 6000+ участников", "Курс со скидкой до 60%"],
            timeline.SlotsFor(15).Select(s => s.Line));
        Assert.DoesNotContain(timeline.Slots, s => s.Argument?.Line == "Скидки до 60%");
    }

    [Fact]
    public void ThirtySecondsNeedArgumentsForEveryRequiredSlot()
    {
        var brief = Brief(A("Свой проект к концу курса", "result", 1), A("Клуб с 6000+ участников", "trust", 3));

        var timeline = Timeline.Build(brief, Format);

        Assert.True(timeline.Fits15);
        Assert.False(timeline.Fits30);
        Assert.Contains("как это работает", timeline.Missing30);
        Assert.Contains("30 с не собрать", Timeline.Report(brief, [timeline]));
    }

    [Fact]
    public void FormatThatNeedsAPriceDoesNotFitWithoutOne()
    {
        var timeline = Timeline.Build(Brief(A("Свой проект", "result", 1)), Format with { Requires = [Directing.Price] });

        Assert.False(timeline.Fits15);
        Assert.Contains("цены", timeline.Unfit);
    }

    [Theory]
    [InlineData("Создайте песню бесплатно", false)]
    [InlineData("Песня от 3 ₽", true)]
    public void PriceCountsOnlyWhenTheOfferLineShowsIt(string line, bool fits)
    {
        var brief = Brief(A("Свой проект к концу курса", "result", 1)) with { MainOffer = new("Песни по вашему тексту", 3, "RUB", "От 3 ₽ за песню", line) };

        var timeline = Timeline.Build(brief, Format with { Requires = [Directing.Price] });

        Assert.Equal(fits, timeline.Unfit is null);
        Assert.Equal(fits ? 3 : null, brief.OfferPrice);
    }

    [Theory]
    [InlineData("Скачивайте в MP3 и WAV", "")]
    [InlineData("Модели в 3D и B2B", "")]
    [InlineData("От 3 ₽ за песню", "3")]
    [InlineData("Скидка 60% и 1 500 ₽", "60 1500")]
    public void DigitsGluedToLettersAreNotNumbers(string text, string numbers)
    {
        Assert.Equal(numbers, string.Join(" ", Verbatim.Numbers(text)));
    }

    [Theory]
    [InlineData("100 МБхранилища — бесплатно", "100 МБ хранилища", true)]
    [InlineData("98% выигранных дел", "98 % выигранных дел", true)]
    [InlineData("Попробовать за 99₽", "Попробовать за 99 ₽", true)]
    [InlineData("Гарантия 30 дней", "Гарантия 60 дней", false)]
    public void PhraseOnTheSiteIsFoundWhateverItsSpaces(string site, string phrase, bool found)
    {
        Assert.Equal(found, Verbatim.Found(site, phrase));
    }

    static readonly AdFormat Reasons = new("three-reasons", "Три причины", "что", "когда", "нет", "хук", "предмет", "фото", [],
    [
        new("hook"),
        new("body", "причина 1", ["result", "ease"]),
        new("body", "пример 1", ["result", "ease"], Only30: true),
        new("body", "причина 2", ["result", "ease"]),
        new("body", "пример 2", ["result", "ease"], Only30: true),
        new("body", "причина 3", ["result", "ease"]),
        new("body", "пример 3", ["result", "ease"], Only30: true),
        new("offer"),
    ]);

    const string Long = "Свой проект в портфолио к концу этого курса";

    [Fact]
    public void FifteenSecondsTakeShorterArgumentsWhenLongOnesCannotBeRead()
    {
        var brief = Brief(A(Long + " 1", "result", 1), A(Long + " 2", "result", 1), A(Long + " 3", "result", 1), A("Каникулы 2 месяца", "ease", 2),
            A(Long + " 4", "result", 1), A(Long + " 5", "result", 1));

        var timeline = Timeline.Build(brief, Reasons);

        Assert.True(timeline.Fits15);
        Assert.Contains(timeline.SlotsFor(15), s => s.Line == "Каникулы 2 месяца");
        Assert.True(timeline.Seconds15 <= 15, $"{timeline.Seconds15}");
    }

    [Fact]
    public void FifteenSecondsThatCannotBeReadDoNotFit()
    {
        var brief = Brief(Enumerable.Range(1, 6).Select(i => A($"{Long} {i}", "result", 1)).ToArray());

        var timeline = Timeline.Build(brief, Reasons);

        Assert.False(timeline.Fits15);
        Assert.Contains("15 с не собрать — строки читаются", Timeline.Report(brief, [timeline]));
    }

    [Theory]
    [InlineData("Песня с вокалом за 1 минуту", "Песня за 1 минуту", true)]
    [InlineData("Digital-рисование у художников-практиков", "Учитесь у художников-практиков", true)]
    [InlineData("Песня за 1 минуту", "1 363 стиля и звука", false)]
    [InlineData("Песня с вокалом за 1 минуту", "Песни на 50+ языках", false)]
    [InlineData("Есть стихи? Услышьте их песней", "Скачивайте в MP3 и WAV", false)]
    [InlineData("Песня с вокалом за 1 минуту", "От 3 ₽ за песню", false)]
    public void ArgumentThatSaysWhatTheHookSaysRepeatsIt(string hook, string line, bool repeats)
    {
        Assert.Equal(repeats, Timeline.Repeats(hook, line));
    }

    [Fact]
    public void BodyDoesNotRepeatTheHook()
    {
        var brief = Brief(A("Песня за 1 минуту", "result", 1), A("Свой проект к концу курса", "result", 1), A("Клуб с 6000+ участников", "trust", 3));

        var timeline = Timeline.Build(brief, Format, hook: "Песня с вокалом за 1 минуту");

        Assert.Equal("Песня с вокалом за 1 минуту", timeline.Slots[0].Line);
        Assert.DoesNotContain(timeline.Slots, s => s.Line == "Песня за 1 минуту");
        Assert.Contains(timeline.Slots, s => s.Line == "Свой проект к концу курса");
    }

    [Fact]
    public void ReportSaysWhatGoesInto15And30Seconds()
    {
        var brief = Brief(A("Свой проект к концу курса", "result", 1), A("Клуб с 6000+ участников", "trust", 3), A("Разбор каждой работы", "how", 2));

        var report = Timeline.Report(brief, [Timeline.Build(brief, Format), Timeline.Build(brief, Format with { Id = "price-reveal", Requires = [Directing.Price] })]);

        Assert.Contains("Доводов: 3", report);
        Assert.Contains("before-after 15 с (9.5 с чтения): хук «Рисуйте как художник» → «Свой проект к концу курса» → «Клуб с 6000+ участников» → оффер «Курс со скидкой до 60%»", report);
        Assert.Contains("price-reveal: не подходит", report);
    }
}
