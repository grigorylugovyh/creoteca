using System.Globalization;
using Creoteca.Render.Capture;

namespace Creoteca.Render.Validation;

public sealed record HardRule(string Code, string Text);

public static class HardRules
{
    public const double MaxSpeed = 0.5;
    public const double MaxZoom = 2;
    public const double PulseGrowth = 1.25;
    public const double PulseSeconds = 1.2;
    public const double MinContrast = 3;
    public const double MinFont = 40;
    public const double SmallPicture = 0.05;
    public const int MaxTextsOnScreen = 2;
    public const int MaxWordsOnScreen = 8;
    public const double MinKickerFont = 28;
    public const double MinOfferFont = 44;
    public const double LineHeight = 1.15;
    public const double WordsPerSecond = 3;
    public const double FinaleSeconds = 2;
    public const double CoverSeconds = 0.5;
    public const double EasePeak = 2;
    public const double TextSideMargin = 0.1;

    public static readonly IReadOnlySet<string> Breakage = new HashSet<string> { "composition.error", "composition.history", "composition.network", "composition.format", "text.id" };

    public static double Px(double value, RenderTarget target) => value * target.Width / 1080;

    public static string SafeZone(RenderTarget target) =>
        $"x {N(target.Width * target.SafeInsets.Left)}–{N(target.Width * (1 - target.SafeInsets.Right))}, y {N(target.Height * target.SafeInsets.Top)}–{N(target.Height * (1 - target.SafeInsets.Bottom))}";

    public static IReadOnlyList<HardRule> Plan(RenderTarget target) =>
    [
        new("safeZone.violation", $"кадр {target.Width}×{target.Height} px; рамка любого текста целиком внутри безопасной зоны {SafeZone(target)}: вне её интерфейс площадки; фото, фон и декор могут выходить за зону и за край кадра"),
        new("text.small", $"кегль текста не меньше {N(Px(MinFont, target))} px; надзаголовок kicker без цифр — не меньше {N(Px(MinKickerFont, target))} px"),
        new("offer.detail", $"цена и её условия (role offer) — не меньше {N(Px(MinOfferFont, target))} px"),
        new("text.fit", $"текст помещается в свой слот не больше чем в maxLines строк: код набирает его шрифтом плана с межстрочным интервалом {LineHeight.ToString(CultureInfo.InvariantCulture)} в каждом формате"),
        new("text.wrap", "число и валюта стоят на одной строке: «41 543 ₽» не разрывается переносом; если цена в слот одной строкой не влезает, сделай слот шире или кегль меньше"),
        new("text.overlap", "рамки текстов, видимых одновременно, не пересекаются, в том числе во время входа и ухода: старая надпись уходит раньше, чем новая занимает её место"),
        new("text.covered", $"предмет или фото на слое выше не закрывает рамку текста, пока текст виден; логотип и картинка меньше {N(SmallPicture * 100)} % кадра не пересекаются с текстом ни на каком слое, кроме надписи на картинке и разметки текста (зачёркивание, подчёркивание, обводка), прикреплённых друг к другу через attachTo"),
        new("motion.fast", $"средняя скорость входа, ухода и переезда — не больше {N(MaxSpeed / EasePeak * target.Height)} px в секунду: исполнитель ведёт движение плавной кривой, в середине оно в {N(EasePeak)} раза быстрее среднего, а площадки меряют пик — {N(MaxSpeed * target.Height)} px в секунду; переезд на 400 px — не короче {N1(400 / (MaxSpeed / EasePeak * target.Height))} с"),
        new("motion.zoom", $"масштаб в плане меняется не больше чем в {N1(Math.Exp(MaxZoom / EasePeak))} раза за секунду, по той же причине: в середине кривой изменение в {N(EasePeak)} раза быстрее"),
    ];

    public static IReadOnlyList<HardRule> Composition(RenderTarget target) =>
    [
        .. Plan(target).Where(r => r.Code is not ("text.fit" or "text.covered" or "motion.fast" or "motion.zoom")),
        new("motion.fast", $"в пике элемент движется не быстрее {N(MaxSpeed * target.Height)} px в секунду, это меряется по кадрам каждые 0.1 с; кривая power2.inOut в середине в {N(EasePeak)} раза быстрее среднего, поэтому вход, уход и переезд из плана делай ровно за длительность плана с кривой не резче power2.inOut (sine.inOut, power1.inOut, power2.inOut; не power3, power4, expo, back), а свои движения — со средней скоростью не больше {N(MaxSpeed / EasePeak * target.Height)} px в секунду"),
        new("motion.zoom", $"масштаб в пике меняется не больше чем в {N1(Math.Exp(MaxZoom * 0.3))} раза за 0.3 с: с кривой power2.inOut — не больше чем в {N1(Math.Exp(MaxZoom / EasePeak))} раза за секунду в среднем"),
        new("composition.format", $"формат {target.Format}, кадр {target.Width}×{target.Height} px, длительность {N(target.Duration)} с"),
        new("composition.error", "код JS выполняется без ошибок на всём таймлайне, в том числе при перемотке в любую точку"),
        new("composition.history", "кадр зависит только от времени: можно tl, gsap вне tl, CSS-анимации, WAAPI, requestAnimationFrame, performance.now, Date.now и таймеры — они идут по времени кадра; нельзя копить состояние от кадра к кадру (счётчик x += 1, физика по шагам): код снимает кадры двумя проходами вперёд и сравнивает их"),
        new("composition.network", "никаких запросов за пределы композиции: фото только из списка ассетов, без внешних ссылок, шрифтов и @import"),
        new("text.id", "каждый читаемый текст лежит внутри элемента с уникальным data-id"),
        new("text.covered", $"картинка, SVG или блок с фоном не лежит поверх текста дольше {N1(CoverSeconds)} с"),
        new("text.clipped", $"текст не обрезан краем своего блока или контейнера с overflow: hidden дольше {N1(CoverSeconds)} с; маска на входе и уходе допустима"),
        new("text.contrast", $"контраст текста с пикселями под ним не меньше {N(MinContrast)}:1 всё время, пока текст виден: светлый текст на фото — на затемнении, тёмный — на светлом фоне"),
        new("motion.pulse", $"элемент не увеличивается в {N1(PulseGrowth)} раза и обратно за {N1(PulseSeconds)} с: пульсации площадки отклоняют; масштаб меняется один раз и держится"),
        new("shape.attr", "форма SVG меняется через morphSVG, а не через attr.d"),
        new("layout.visible", "каждый элемент плана виден всё время, пока план его показывает: от конца входа до начала ухода; уход делай твином opacity или autoAlpha до 0, а не set visibility"),
        new("layout.box", "каждый элемент плана — прямой ребёнок #stage со своим data-id; место и размер задаёт код по рамке плана, двигай элемент только трансформациями"),
        new("script.reading", $"каждая строка сценария видна целиком не меньше чем число слов / {N(WordsPerSecond)} с, но не меньше 1 с"),
        new("finale.offer", $"последние {N(FinaleSeconds)} с одновременно видны бренд и главный оффер с ценой и всеми числами её условий, если цена есть"),
        new("facts.numbers", "каждое итоговое число в кадре есть в фактах сайта; промежуточные значения счётчика допустимы"),
    ];

    public static string Text(IEnumerable<HardRule> rules) => string.Join("\n", rules.Select(r => $"- {r.Text}."));

    static string N(double value) => Math.Round(value).ToString(CultureInfo.InvariantCulture);

    static string N1(double value) => Math.Round(value, 1).ToString(CultureInfo.InvariantCulture);
}
