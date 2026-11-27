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

    [Fact]
    public void ReportSaysWhatGoesInto15And30Seconds()
    {
        var brief = Brief(A("Свой проект к концу курса", "result", 1), A("Клуб с 6000+ участников", "trust", 3), A("Разбор каждой работы", "how", 2));

        var report = Timeline.Report(brief, [Timeline.Build(brief, Format), Timeline.Build(brief, Format with { Id = "price-reveal", Requires = [Directing.Price] })]);

        Assert.Contains("Доводов: 3", report);
        Assert.Contains("before-after 15 с: хук «Рисуйте как художник» → «Свой проект к концу курса» → «Клуб с 6000+ участников» → оффер «Курс со скидкой до 60%»", report);
        Assert.Contains("price-reveal: не подходит", report);
    }
}
