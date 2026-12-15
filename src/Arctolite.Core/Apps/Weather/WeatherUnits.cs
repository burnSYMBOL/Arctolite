using System.Globalization;

namespace Arctolite.Core.Apps.Weather;

public enum TempUnit { Celsius, Fahrenheit }
public enum WindUnit { Kmh, Mph, Ms, Knots }
public enum PrecipUnit { Mm, Inch }

/// <summary>The units the app shows (the forecast itself is always metric).</summary>
public sealed record Units(TempUnit Temp, WindUnit Wind, PrecipUnit Precip)
{
    public static Units Metric => new(TempUnit.Celsius, WindUnit.Kmh, PrecipUnit.Mm);
    public static Units Imperial => new(TempUnit.Fahrenheit, WindUnit.Mph, PrecipUnit.Inch);

    bool Imperialish => Temp == TempUnit.Fahrenheit;

    public double ToTemp(double c) => Temp == TempUnit.Fahrenheit ? c * 9 / 5 + 32 : c;

    /// <summary>"21°" (rounded; "--" when unknown).</summary>
    public string Deg(double c) => double.IsFinite(c) ? Math.Round(ToTemp(c)).ToString("0", CultureInfo.CurrentCulture) + "°" : "--";

    public double ToWind(double kmh) => Wind switch { WindUnit.Mph => kmh / 1.609344, WindUnit.Ms => kmh / 3.6, WindUnit.Knots => kmh / 1.852, _ => kmh };
    public string WindLabel => Wind switch { WindUnit.Mph => "mph", WindUnit.Ms => "m/s", WindUnit.Knots => "kn", _ => "km/h" };
    public string WindText(double kmh) => double.IsFinite(kmh) ? $"{Math.Round(ToWind(kmh)):0} {WindLabel}" : "--";

    public string PrecipText(double mm) => !double.IsFinite(mm) ? "--" : Precip == PrecipUnit.Inch
        ? (mm / 25.4).ToString(mm / 25.4 < 0.1 && mm > 0 ? "0.00" : "0.0", CultureInfo.CurrentCulture) + " in"
        : mm.ToString(mm < 10 && mm % 1 != 0 ? "0.0" : "0", CultureInfo.CurrentCulture) + " mm";

    /// <summary>Visibility from metres: miles for imperial, km otherwise.</summary>
    public string VisibilityText(double metres)
    {
        if (!double.IsFinite(metres)) return "--";
        if (Imperialish) { double mi = metres / 1609.344; return (mi < 10 ? mi.ToString("0.#", CultureInfo.CurrentCulture) : Math.Round(mi).ToString("0", CultureInfo.CurrentCulture)) + " mi"; }
        double km = metres / 1000; return (km < 10 ? km.ToString("0.#", CultureInfo.CurrentCulture) : Math.Round(km).ToString("0", CultureInfo.CurrentCulture)) + " km";
    }

    /// <summary>Pressure from hPa: inches of mercury for imperial.</summary>
    public string PressureText(double hpa) => !double.IsFinite(hpa) ? "--" : Imperialish
        ? (hpa * 0.0295299830714).ToString("0.00", CultureInfo.CurrentCulture) + " inHg"
        : Math.Round(hpa).ToString("0", CultureInfo.CurrentCulture) + " hPa";
}

/// <summary>Plain-English descriptions for the cards.</summary>
public static class WeatherText
{
    public static string Compass(double degrees)
    {
        if (!double.IsFinite(degrees)) return "";
        string[] names = { "N", "NNE", "NE", "ENE", "E", "ESE", "SE", "SSE", "S", "SSW", "SW", "WSW", "W", "WNW", "NW", "NNW" };
        int i = (int)Math.Round(((degrees % 360) + 360) % 360 / 22.5) % 16;
        return names[i];
    }

    public static string UvLevel(double uv) => !double.IsFinite(uv) ? "" : uv switch
    {
        < 3 => "Low", < 6 => "Moderate", < 8 => "High", < 11 => "Very high", _ => "Extreme",
    };

    public static string UvAdvice(double uv) => !double.IsFinite(uv) ? "" : uv switch
    {
        < 3 => "Low for the rest of the day.",
        < 6 => "Use sun protection around midday.",
        < 8 => "Use sun protection until late afternoon.",
        _ => "Avoid the midday sun; sunscreen, hat and shade.",
    };

    /// <summary>US AQI bands (EPA).</summary>
    public static string AqiLevel(double aqi) => !double.IsFinite(aqi) ? "" : aqi switch
    {
        <= 50 => "Good", <= 100 => "Moderate", <= 150 => "Unhealthy for sensitive groups", <= 200 => "Unhealthy", <= 300 => "Very unhealthy", _ => "Hazardous",
    };

    public static string AqiAdvice(double aqi) => !double.IsFinite(aqi) ? "" : aqi switch
    {
        <= 50 => "Air quality is great for outdoor activity.",
        <= 100 => "Acceptable; unusually sensitive people may want to take it easy outdoors.",
        <= 150 => "Sensitive groups should reduce long or heavy exertion outdoors.",
        <= 200 => "Everyone should reduce long or heavy exertion outdoors.",
        _ => "Avoid outdoor activity if you can.",
    };

    /// <summary>"Humid" style one-liners.</summary>
    public static string HumidityNote(double humidity, double dewC, Units u) =>
        !double.IsFinite(humidity) ? "" : double.IsFinite(dewC) ? $"The dew point is {u.Deg(dewC)} right now." : "";

    public static string FeelsNote(double temp, double feels) => !double.IsFinite(temp) || !double.IsFinite(feels) ? "" :
        feels < temp - 1.5 ? "Wind is making it feel colder." : feels > temp + 1.5 ? "Humidity is making it feel warmer." : "Similar to the actual temperature.";

    public static string VisibilityNote(double metres) => !double.IsFinite(metres) ? "" : metres switch
    {
        >= 10000 => "Perfectly clear view.", >= 5000 => "Good visibility.", >= 1000 => "Haze is reducing visibility.", _ => "Fog is reducing visibility a lot.",
    };

    /// <summary>"Sunset 17:42" or "Sunrise 07:10" depending on what comes next.</summary>
    public static (string Label, DateTime? Time, DateTime? Other) NextSun(Forecast f)
    {
        var today = f.Today;
        if (today is null) return ("Sunset", null, null);
        if (today.Sunrise is { } rise && f.LocalNow < rise) return ("Sunrise", rise, today.Sunset);
        if (today.Sunset is { } set && f.LocalNow < set) return ("Sunset", set, today.Sunrise);
        var tomorrow = f.Days.Count > 1 ? f.Days[1] : null;
        return ("Sunrise", tomorrow?.Sunrise, tomorrow?.Sunset ?? today.Sunset);
    }

    /// <summary>A one-sentence summary for the hourly card ("Rain expected around 15:00.").</summary>
    public static string HourlySummary(Forecast f, Func<int, bool, string> describe)
    {
        var wet = f.Hours.Skip(1).Take(24).FirstOrDefault(h => h.PrecipChance >= 50 || h.Precip >= 0.5);
        if (wet is not null && !IsWet(f.Code))
            return $"{describe(wet.Code, wet.IsDay)} likely around {wet.Time:HH:mm}.";
        if (IsWet(f.Code))
        {
            var dry = f.Hours.Skip(1).Take(24).FirstOrDefault(h => h.PrecipChance < 30 && h.Precip < 0.1);
            return dry is null ? "Wet weather continuing all day." : $"Drying out around {dry.Time:HH:mm}.";
        }
        var gust = double.IsFinite(f.WindGusts) && f.WindGusts > 50;
        return gust ? "Gusty winds right now." : $"{describe(f.Code, f.IsDay)} conditions expected for the next hours.";
    }

    static bool IsWet(int code) => code is >= 51 and <= 67 or >= 80 and <= 82 or >= 95 or >= 71 and <= 77 or 85 or 86;
}
