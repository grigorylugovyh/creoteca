using Creoteca.Generation.Stages;

namespace Creoteca.Generation.Tests;

public class PlanLayoutTests
{
    [Fact]
    public void TextBoxGetsSlackSoARoundedWidthDoesNotWrapIt()
    {
        var direction = new CreativeDirection(
            "лист", "лист", "спокойно", new("#0F2A1F", "#F4F7F2", "#7BD389"), new("Manrope", "Golos Text"),
            "мягко", "лист", [], [new("step-1", "финал", "", 0, 15)],
            Elements:
            [
                new("brand", "название", "бренд", null, new(0, "стоит", 0), Text: "Бюро Третий День", Box: new(108, 1159.5, 450, 59.9), Font: "body", FontSize: 49.92, MaxLines: 1, Layer: 3),
                new("leaf", "лист", "мотив", null, new(0, "стоит", 0), Box: new(600, 300, 200, 250), Layer: 2),
            ]);

        var css = PlanLayout.Css(direction);

        Assert.Contains("[data-id=\"brand\"] { position: absolute !important; left: 108px !important; top: 1159.5px !important; width: 451px !important;", css);
        Assert.Contains("[data-id=\"leaf\"] { position: absolute !important; left: 600px !important; top: 300px !important; width: 200px !important;", css);
    }
}
