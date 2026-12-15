namespace Arctolite.Core.Apps.AI.Tools;

/// <summary>Every built-in tool, in the order the tools list shows them.</summary>
public static class BuiltInTools
{
    public static List<IAITool> Create() => new()
    {
        // Math and money
        new CalculatorTool(), new ScientificTool(), new UnitConvertTool(), new PercentTool(), new LoanTool(), new BmiTool(), new RomanTool(), new RandomTool(), new CurrencyTool(),
        // Time
        new DateTool(), new TimeZoneTool(), new HolidayTool(),
        // Weather, sky and science
        new WeatherTool(), new AirQualityTool(), new SunTool(), new MoonTool(), new EclipseTool(), new ElementTool(), new EarthquakeTool(), new NasaTool(),
        new ResearchTool(), new ArxivTool(), new CitationTool(),
        // Reference and places
        new WikipediaTool(), new DictionaryTool(), new BooksTool(), new NewsTool(), new PlaceTool(), new CountryTool(),
        // Data
        new EconomyTool(), new StockTool(), new CsvTool(), new SpreadsheetTool(),
        // Developer and text
        new HashTool(), new UuidTool(), new PasswordTool(), new EncodeTool(), new JsonTool(), new TextTool(), new QrTool(), new ColorTool(), new NumberBaseTool(),
        new GitHubTool(), new PyPiTool(), new NpmTool(), new SiteMetadataTool(), new IpTool(),
    };
}
