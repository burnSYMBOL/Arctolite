using System.Collections.Concurrent;
using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace Arctolite.Core.Apps.AI.Tools;

/// <summary>
/// Place names → coordinates without the internet. Built in: US states, Canadian provinces, Australian states, the UK's
/// nations, ~200 big cities and the capital of most countries (coordinates rounded to ~1 km, enough for sunrise times
/// and eclipses). With the offline places pack (GeoNames' cities15000: every town over 15,000 people, CC BY 4.0) any
/// sizeable town is found too, "Columbus, OH" style hints included.
/// </summary>
public static class Gazetteer
{
    /// <summary>The pack's files in the offline folder.</summary>
    public const string CitiesFile = "cities15000.txt", Admin1File = "admin1CodesASCII.txt";
    public const string Credit = "Places: [GeoNames](https://www.geonames.org/) (CC BY 4.0)";

    sealed record Place(string Name, string Detail, double Lat, double Lon, string Tz, string Country, string Kind, long Population);

    // name|lat|lon|tz — regions first (states, provinces), then cities. "Kind" is decided by the list they're in.
    const string Regions =
        "Alabama|32.8|-86.8|America/Chicago;Alaska|61.4|-150.0|America/Anchorage;Arizona|34.3|-111.7|America/Phoenix;Arkansas|34.9|-92.4|America/Chicago;" +
        "California|37.2|-119.5|America/Los_Angeles;Colorado|39.0|-105.5|America/Denver;Connecticut|41.6|-72.7|America/New_York;Delaware|39.0|-75.5|America/New_York;" +
        "Florida|28.6|-82.4|America/New_York;Georgia|32.7|-83.4|America/New_York;Hawaii|20.8|-156.3|Pacific/Honolulu;Idaho|44.4|-114.6|America/Boise;" +
        "Illinois|40.0|-89.2|America/Chicago;Indiana|39.9|-86.3|America/Indiana/Indianapolis;Iowa|42.1|-93.5|America/Chicago;Kansas|38.5|-98.4|America/Chicago;" +
        "Kentucky|37.5|-85.3|America/New_York;Louisiana|31.1|-92.0|America/Chicago;Maine|45.4|-69.2|America/New_York;Maryland|39.0|-76.8|America/New_York;" +
        "Massachusetts|42.3|-71.8|America/New_York;Michigan|43.3|-84.5|America/Detroit;Minnesota|46.3|-94.3|America/Chicago;Mississippi|32.7|-89.7|America/Chicago;" +
        "Missouri|38.4|-92.5|America/Chicago;Montana|47.0|-109.6|America/Denver;Nebraska|41.5|-99.8|America/Chicago;Nevada|39.3|-116.6|America/Los_Angeles;" +
        "New Hampshire|43.7|-71.6|America/New_York;New Jersey|40.2|-74.7|America/New_York;New Mexico|34.4|-106.1|America/Denver;New York State|42.9|-75.5|America/New_York;" +
        "North Carolina|35.6|-79.4|America/New_York;North Dakota|47.5|-100.5|America/Chicago;Ohio|40.3|-82.8|America/New_York;Oklahoma|35.6|-97.5|America/Chicago;" +
        "Oregon|43.9|-120.6|America/Los_Angeles;Pennsylvania|40.9|-77.8|America/New_York;Rhode Island|41.7|-71.5|America/New_York;South Carolina|33.9|-80.9|America/New_York;" +
        "South Dakota|44.4|-100.2|America/Chicago;Tennessee|35.9|-86.4|America/Chicago;Texas|31.5|-99.3|America/Chicago;Utah|39.3|-111.7|America/Denver;" +
        "Vermont|44.1|-72.7|America/New_York;Virginia|37.5|-78.8|America/New_York;Washington State|47.4|-120.5|America/Los_Angeles;West Virginia|38.6|-80.6|America/New_York;" +
        "Wisconsin|44.6|-89.9|America/Chicago;Wyoming|43.0|-107.5|America/Denver;District of Columbia|38.9|-77.0|America/New_York;Puerto Rico|18.2|-66.5|America/Puerto_Rico;" +
        "Ontario|44.5|-79.5|America/Toronto;Quebec|46.8|-71.2|America/Toronto;British Columbia|49.5|-123.0|America/Vancouver;Alberta|52.5|-114.0|America/Edmonton;" +
        "Manitoba|50.5|-97.5|America/Winnipeg;Saskatchewan|52.0|-106.0|America/Regina;Nova Scotia|45.0|-63.0|America/Halifax;New Brunswick|46.5|-66.0|America/Moncton;" +
        "Newfoundland and Labrador|48.5|-56.0|America/St_Johns;Prince Edward Island|46.3|-63.2|America/Halifax;" +
        "New South Wales|-33.0|148.0|Australia/Sydney;Victoria|-37.0|144.5|Australia/Melbourne;Queensland|-22.0|145.0|Australia/Brisbane;Western Australia|-31.0|117.0|Australia/Perth;" +
        "South Australia|-33.0|137.0|Australia/Adelaide;Tasmania|-42.0|146.6|Australia/Hobart;Northern Territory|-19.5|133.0|Australia/Darwin;" +
        "England|52.5|-1.5|Europe/London;Scotland|56.5|-4.2|Europe/London;Wales|52.3|-3.7|Europe/London;Northern Ireland|54.6|-6.7|Europe/London";

    /// <summary>Which country each region above is in (by index ranges in <see cref="Regions"/>).</summary>
    static string RegionCountry(int i) => i < 52 ? "US" : i < 62 ? "CA" : i < 69 ? "AU" : "GB";

    const string Cities =
        "London|51.507|-0.128|Europe/London|GB;Paris|48.857|2.352|Europe/Paris|FR;Berlin|52.52|13.405|Europe/Berlin|DE;Madrid|40.417|-3.704|Europe/Madrid|ES;" +
        "Barcelona|41.385|2.173|Europe/Madrid|ES;Rome|41.903|12.496|Europe/Rome|IT;Milan|45.464|9.19|Europe/Rome|IT;Amsterdam|52.368|4.904|Europe/Amsterdam|NL;" +
        "Brussels|50.85|4.352|Europe/Brussels|BE;Vienna|48.208|16.373|Europe/Vienna|AT;Zurich|47.377|8.541|Europe/Zurich|CH;Geneva|46.204|6.143|Europe/Zurich|CH;" +
        "Bern|46.948|7.447|Europe/Zurich|CH;Stockholm|59.329|18.069|Europe/Stockholm|SE;Oslo|59.914|10.752|Europe/Oslo|NO;Copenhagen|55.676|12.568|Europe/Copenhagen|DK;" +
        "Helsinki|60.17|24.938|Europe/Helsinki|FI;Dublin|53.35|-6.26|Europe/Dublin|IE;Lisbon|38.722|-9.139|Europe/Lisbon|PT;Prague|50.075|14.438|Europe/Prague|CZ;" +
        "Warsaw|52.23|21.012|Europe/Warsaw|PL;Budapest|47.498|19.04|Europe/Budapest|HU;Athens|37.984|23.728|Europe/Athens|GR;Istanbul|41.008|28.978|Europe/Istanbul|TR;" +
        "Ankara|39.934|32.86|Europe/Istanbul|TR;Moscow|55.756|37.617|Europe/Moscow|RU;Saint Petersburg|59.939|30.316|Europe/Moscow|RU;Kyiv|50.45|30.524|Europe/Kyiv|UA;" +
        "Bucharest|44.427|26.103|Europe/Bucharest|RO;Sofia|42.698|23.322|Europe/Sofia|BG;Belgrade|44.787|20.457|Europe/Belgrade|RS;Zagreb|45.815|15.982|Europe/Zagreb|HR;" +
        "Edinburgh|55.953|-3.189|Europe/London|GB;Manchester|53.481|-2.243|Europe/London|GB;Birmingham|52.486|-1.89|Europe/London|GB;Glasgow|55.864|-4.252|Europe/London|GB;" +
        "Cardiff|51.481|-3.179|Europe/London|GB;Belfast|54.597|-5.93|Europe/London|GB;Munich|48.135|11.582|Europe/Berlin|DE;Frankfurt|50.11|8.682|Europe/Berlin|DE;" +
        "Hamburg|53.551|9.994|Europe/Berlin|DE;Cologne|50.938|6.96|Europe/Berlin|DE;Reykjavik|64.147|-21.942|Atlantic/Reykjavik|IS;Tallinn|59.437|24.754|Europe/Tallinn|EE;" +
        "Riga|56.95|24.105|Europe/Riga|LV;Vilnius|54.687|25.28|Europe/Vilnius|LT;Minsk|53.904|27.562|Europe/Minsk|BY;Bratislava|48.149|17.107|Europe/Bratislava|SK;" +
        "Ljubljana|46.057|14.506|Europe/Ljubljana|SI;Luxembourg|49.611|6.13|Europe/Luxembourg|LU;Valletta|35.899|14.514|Europe/Malta|MT;Nicosia|35.186|33.382|Asia/Nicosia|CY;" +
        "Tirana|41.327|19.819|Europe/Tirane|AL;Skopje|41.998|21.425|Europe/Skopje|MK;Sarajevo|43.856|18.413|Europe/Sarajevo|BA;Podgorica|42.441|19.262|Europe/Podgorica|ME;" +
        "Chisinau|47.011|28.863|Europe/Chisinau|MD;Monaco|43.738|7.425|Europe/Monaco|MC;Andorra la Vella|42.507|1.522|Europe/Andorra|AD;Marseille|43.296|5.37|Europe/Paris|FR;" +
        "Lyon|45.764|4.836|Europe/Paris|FR;Naples|40.852|14.268|Europe/Rome|IT;Venice|45.441|12.316|Europe/Rome|IT;Florence|43.77|11.256|Europe/Rome|IT;Porto|41.158|-8.629|Europe/Lisbon|PT;" +
        "Seville|37.389|-5.984|Europe/Madrid|ES;Valencia|39.47|-0.376|Europe/Madrid|ES;Krakow|50.065|19.945|Europe/Warsaw|PL;Rotterdam|51.924|4.478|Europe/Amsterdam|NL;" +
        "New York|40.713|-74.006|America/New_York|US;Boston|42.36|-71.059|America/New_York|US;Washington|38.907|-77.037|America/New_York|US;Miami|25.762|-80.192|America/New_York|US;" +
        "Atlanta|33.749|-84.388|America/New_York|US;Philadelphia|39.953|-75.165|America/New_York|US;Detroit|42.331|-83.046|America/Detroit|US;Chicago|41.878|-87.63|America/Chicago|US;" +
        "Dallas|32.777|-96.797|America/Chicago|US;Houston|29.76|-95.37|America/Chicago|US;Austin|30.267|-97.743|America/Chicago|US;New Orleans|29.951|-90.072|America/Chicago|US;" +
        "Minneapolis|44.978|-93.265|America/Chicago|US;Denver|39.739|-104.99|America/Denver|US;Phoenix|33.448|-112.074|America/Phoenix|US;Salt Lake City|40.761|-111.891|America/Denver|US;" +
        "Los Angeles|34.052|-118.244|America/Los_Angeles|US;San Francisco|37.775|-122.419|America/Los_Angeles|US;Seattle|47.606|-122.332|America/Los_Angeles|US;" +
        "Portland|45.515|-122.679|America/Los_Angeles|US;Las Vegas|36.17|-115.14|America/Los_Angeles|US;San Diego|32.716|-117.161|America/Los_Angeles|US;" +
        "San Jose|37.338|-121.886|America/Los_Angeles|US;Sacramento|38.582|-121.494|America/Los_Angeles|US;Anchorage|61.218|-149.9|America/Anchorage|US;Honolulu|21.307|-157.858|Pacific/Honolulu|US;" +
        "Columbus|39.961|-82.999|America/New_York|US;Cleveland|41.499|-81.694|America/New_York|US;Cincinnati|39.103|-84.512|America/New_York|US;Dayton|39.759|-84.192|America/New_York|US;" +
        "Toledo|41.654|-83.537|America/New_York|US;Akron|41.081|-81.519|America/New_York|US;Pittsburgh|40.441|-79.996|America/New_York|US;Baltimore|39.29|-76.612|America/New_York|US;" +
        "Nashville|36.163|-86.781|America/Chicago|US;Memphis|35.149|-90.049|America/Chicago|US;Charlotte|35.227|-80.843|America/New_York|US;Raleigh|35.78|-78.639|America/New_York|US;" +
        "San Antonio|29.424|-98.494|America/Chicago|US;Fort Worth|32.755|-97.331|America/Chicago|US;El Paso|31.762|-106.485|America/Denver|US;Kansas City|39.1|-94.579|America/Chicago|US;" +
        "St. Louis|38.627|-90.199|America/Chicago|US;Indianapolis|39.768|-86.158|America/Indiana/Indianapolis|US;Milwaukee|43.039|-87.906|America/Chicago|US;" +
        "Louisville|38.253|-85.759|America/Kentucky/Louisville|US;Orlando|28.538|-81.379|America/New_York|US;Tampa|27.951|-82.457|America/New_York|US;Jacksonville|30.332|-81.656|America/New_York|US;" +
        "Buffalo|42.886|-78.878|America/New_York|US;Albuquerque|35.084|-106.65|America/Denver|US;Tucson|32.222|-110.975|America/Phoenix|US;Oklahoma City|35.468|-97.516|America/Chicago|US;" +
        "Omaha|41.257|-95.934|America/Chicago|US;Richmond|37.541|-77.436|America/New_York|US;Boise|43.615|-116.202|America/Boise|US;Toronto|43.653|-79.383|America/Toronto|CA;" +
        "Montreal|45.502|-73.567|America/Toronto|CA;Ottawa|45.422|-75.697|America/Toronto|CA;Quebec City|46.814|-71.208|America/Toronto|CA;Calgary|51.045|-114.072|America/Edmonton|CA;" +
        "Edmonton|53.546|-113.494|America/Edmonton|CA;Vancouver|49.283|-123.121|America/Vancouver|CA;Winnipeg|49.895|-97.138|America/Winnipeg|CA;Halifax|44.649|-63.575|America/Halifax|CA;" +
        "St. John's|47.561|-52.713|America/St_Johns|CA;Mexico City|19.433|-99.133|America/Mexico_City|MX;Guadalajara|20.659|-103.349|America/Mexico_City|MX;Monterrey|25.686|-100.316|America/Monterrey|MX;" +
        "Cancun|21.161|-86.851|America/Cancun|MX;Havana|23.113|-82.366|America/Havana|CU;Panama City|8.983|-79.517|America/Panama|PA;San Juan|18.466|-66.106|America/Puerto_Rico|PR;" +
        "Kingston|17.971|-76.793|America/Jamaica|JM;Nassau|25.047|-77.355|America/Nassau|BS;Santo Domingo|18.486|-69.931|America/Santo_Domingo|DO;Guatemala City|14.634|-90.506|America/Guatemala|GT;" +
        "San Salvador|13.693|-89.218|America/El_Salvador|SV;Tegucigalpa|14.072|-87.192|America/Tegucigalpa|HN;Managua|12.115|-86.236|America/Managua|NI;San Jose (Costa Rica)|9.928|-84.091|America/Costa_Rica|CR;" +
        "Sao Paulo|-23.551|-46.633|America/Sao_Paulo|BR;Rio de Janeiro|-22.907|-43.173|America/Sao_Paulo|BR;Brasilia|-15.794|-47.882|America/Sao_Paulo|BR;Buenos Aires|-34.604|-58.382|America/Argentina/Buenos_Aires|AR;" +
        "Santiago|-33.449|-70.669|America/Santiago|CL;Lima|-12.046|-77.043|America/Lima|PE;Bogota|4.711|-74.072|America/Bogota|CO;Medellin|6.244|-75.581|America/Bogota|CO;Caracas|10.481|-66.904|America/Caracas|VE;" +
        "Quito|-0.18|-78.468|America/Guayaquil|EC;La Paz|-16.49|-68.119|America/La_Paz|BO;Asuncion|-25.264|-57.576|America/Asuncion|PY;Montevideo|-34.901|-56.164|America/Montevideo|UY;" +
        "Tokyo|35.676|139.65|Asia/Tokyo|JP;Osaka|34.694|135.502|Asia/Tokyo|JP;Kyoto|35.012|135.768|Asia/Tokyo|JP;Sapporo|43.062|141.354|Asia/Tokyo|JP;Seoul|37.567|126.978|Asia/Seoul|KR;" +
        "Busan|35.18|129.076|Asia/Seoul|KR;Pyongyang|39.039|125.763|Asia/Pyongyang|KP;Beijing|39.904|116.407|Asia/Shanghai|CN;Shanghai|31.23|121.474|Asia/Shanghai|CN;Shenzhen|22.543|114.058|Asia/Shanghai|CN;" +
        "Guangzhou|23.129|113.264|Asia/Shanghai|CN;Chengdu|30.573|104.066|Asia/Shanghai|CN;Hong Kong|22.319|114.169|Asia/Hong_Kong|HK;Taipei|25.033|121.565|Asia/Taipei|TW;Singapore|1.352|103.82|Asia/Singapore|SG;" +
        "Kuala Lumpur|3.139|101.687|Asia/Kuala_Lumpur|MY;Bangkok|13.756|100.502|Asia/Bangkok|TH;Jakarta|-6.208|106.846|Asia/Jakarta|ID;Bali|-8.34|115.092|Asia/Makassar|ID;Manila|14.6|120.984|Asia/Manila|PH;" +
        "Hanoi|21.028|105.854|Asia/Ho_Chi_Minh|VN;Ho Chi Minh City|10.823|106.63|Asia/Ho_Chi_Minh|VN;Phnom Penh|11.556|104.928|Asia/Phnom_Penh|KH;Vientiane|17.975|102.633|Asia/Vientiane|LA;" +
        "Yangon|16.866|96.195|Asia/Yangon|MM;Naypyidaw|19.763|96.079|Asia/Yangon|MM;Delhi|28.704|77.102|Asia/Kolkata|IN;New Delhi|28.614|77.209|Asia/Kolkata|IN;Mumbai|19.076|72.878|Asia/Kolkata|IN;" +
        "Bangalore|12.972|77.595|Asia/Kolkata|IN;Bengaluru|12.972|77.595|Asia/Kolkata|IN;Kolkata|22.573|88.364|Asia/Kolkata|IN;Chennai|13.083|80.271|Asia/Kolkata|IN;Hyderabad|17.385|78.487|Asia/Kolkata|IN;" +
        "Karachi|24.861|67.01|Asia/Karachi|PK;Lahore|31.52|74.359|Asia/Karachi|PK;Islamabad|33.684|73.048|Asia/Karachi|PK;Dhaka|23.81|90.413|Asia/Dhaka|BD;Kathmandu|27.717|85.324|Asia/Kathmandu|NP;" +
        "Thimphu|27.472|89.639|Asia/Thimphu|BT;Colombo|6.927|79.861|Asia/Colombo|LK;Male|4.175|73.509|Indian/Maldives|MV;Dubai|25.205|55.271|Asia/Dubai|AE;Abu Dhabi|24.454|54.377|Asia/Dubai|AE;" +
        "Doha|25.286|51.533|Asia/Qatar|QA;Manama|26.229|50.586|Asia/Bahrain|BH;Kuwait City|29.376|47.977|Asia/Kuwait|KW;Muscat|23.588|58.383|Asia/Muscat|OM;Riyadh|24.713|46.675|Asia/Riyadh|SA;" +
        "Jeddah|21.486|39.193|Asia/Riyadh|SA;Mecca|21.389|39.858|Asia/Riyadh|SA;Sanaa|15.369|44.191|Asia/Aden|YE;Tehran|35.689|51.389|Asia/Tehran|IR;Baghdad|33.315|44.366|Asia/Baghdad|IQ;" +
        "Damascus|33.514|36.277|Asia/Damascus|SY;Jerusalem|31.768|35.214|Asia/Jerusalem|IL;Tel Aviv|32.085|34.782|Asia/Jerusalem|IL;Beirut|33.894|35.502|Asia/Beirut|LB;Amman|31.954|35.911|Asia/Amman|JO;" +
        "Kabul|34.555|69.207|Asia/Kabul|AF;Tashkent|41.299|69.24|Asia/Tashkent|UZ;Almaty|43.222|76.851|Asia/Almaty|KZ;Astana|51.169|71.449|Asia/Almaty|KZ;Bishkek|42.875|74.57|Asia/Bishkek|KG;" +
        "Dushanbe|38.56|68.787|Asia/Dushanbe|TJ;Ashgabat|37.96|58.326|Asia/Ashgabat|TM;Baku|40.409|49.867|Asia/Baku|AZ;Tbilisi|41.716|44.783|Asia/Tbilisi|GE;Yerevan|40.179|44.499|Asia/Yerevan|AM;" +
        "Ulaanbaatar|47.886|106.906|Asia/Ulaanbaatar|MN;Vladivostok|43.115|131.886|Asia/Vladivostok|RU;Novosibirsk|55.008|82.935|Asia/Novosibirsk|RU;Bandar Seri Begawan|4.903|114.94|Asia/Brunei|BN;" +
        "Sydney|-33.869|151.209|Australia/Sydney|AU;Melbourne|-37.814|144.963|Australia/Melbourne|AU;Brisbane|-27.47|153.026|Australia/Brisbane|AU;Perth|-31.951|115.861|Australia/Perth|AU;" +
        "Adelaide|-34.929|138.601|Australia/Adelaide|AU;Darwin|-12.463|130.842|Australia/Darwin|AU;Hobart|-42.882|147.327|Australia/Hobart|AU;Canberra|-35.281|149.13|Australia/Sydney|AU;" +
        "Auckland|-36.848|174.763|Pacific/Auckland|NZ;Wellington|-41.287|174.776|Pacific/Auckland|NZ;Christchurch|-43.532|172.637|Pacific/Auckland|NZ;Suva|-18.124|178.45|Pacific/Fiji|FJ;" +
        "Port Moresby|-9.443|147.18|Pacific/Port_Moresby|PG;Cairo|30.044|31.236|Africa/Cairo|EG;Johannesburg|-26.204|28.047|Africa/Johannesburg|ZA;Cape Town|-33.925|18.424|Africa/Johannesburg|ZA;" +
        "Pretoria|-25.747|28.229|Africa/Johannesburg|ZA;Durban|-29.858|31.022|Africa/Johannesburg|ZA;Lagos|6.524|3.379|Africa/Lagos|NG;Abuja|9.076|7.399|Africa/Lagos|NG;Nairobi|-1.292|36.822|Africa/Nairobi|KE;" +
        "Casablanca|33.573|-7.59|Africa/Casablanca|MA;Rabat|34.02|-6.841|Africa/Casablanca|MA;Marrakesh|31.629|-7.981|Africa/Casablanca|MA;Accra|5.604|-0.187|Africa/Accra|GH;" +
        "Addis Ababa|8.98|38.757|Africa/Addis_Ababa|ET;Kinshasa|-4.441|15.266|Africa/Kinshasa|CD;Tunis|36.806|10.181|Africa/Tunis|TN;Algiers|36.754|3.059|Africa/Algiers|DZ;Tripoli|32.887|13.191|Africa/Tripoli|LY;" +
        "Khartoum|15.501|32.56|Africa/Khartoum|SD;Juba|4.859|31.571|Africa/Juba|SS;Dakar|14.716|-17.467|Africa/Dakar|SN;Bamako|12.639|-8.003|Africa/Bamako|ML;Niamey|13.512|2.112|Africa/Niamey|NE;" +
        "Ouagadougou|12.371|-1.52|Africa/Ouagadougou|BF;Abidjan|5.36|-4.008|Africa/Abidjan|CI;Yamoussoukro|6.827|-5.289|Africa/Abidjan|CI;Yaounde|3.848|11.502|Africa/Douala|CM;Luanda|-8.839|13.289|Africa/Luanda|AO;" +
        "Kampala|0.348|32.582|Africa/Kampala|UG;Kigali|-1.944|30.062|Africa/Kigali|RW;Dar es Salaam|-6.792|39.208|Africa/Dar_es_Salaam|TZ;Dodoma|-6.163|35.752|Africa/Dar_es_Salaam|TZ;" +
        "Lusaka|-15.387|28.323|Africa/Lusaka|ZM;Harare|-17.825|31.033|Africa/Harare|ZW;Maputo|-25.969|32.573|Africa/Maputo|MZ;Windhoek|-22.56|17.066|Africa/Windhoek|NA;Gaborone|-24.628|25.923|Africa/Gaborone|BW;" +
        "Antananarivo|-18.879|47.508|Indian/Antananarivo|MG;Mogadishu|2.047|45.318|Africa/Mogadishu|SO;Asmara|15.322|38.925|Africa/Asmara|ER;Lome|6.131|1.223|Africa/Lome|TG;Porto-Novo|6.497|2.605|Africa/Porto-Novo|BJ;" +
        "Gitega|-3.428|29.925|Africa/Bujumbura|BI;Port of Spain|10.654|-61.502|America/Port_of_Spain|TT;Bridgetown|13.097|-59.618|America/Barbados|BB;Belmopan|17.251|-88.759|America/Belize|BZ;" +
        "Port-au-Prince|18.594|-72.307|America/Port-au-Prince|HT;Nuuk|64.181|-51.694|America/Nuuk|GL";

    /// <summary>Country → its capital in <see cref="Cities"/> (for "visible in Japan"). Big countries are approximated by the capital.</summary>
    const string Capitals =
        "AF:Kabul;AL:Tirana;DZ:Algiers;AD:Andorra la Vella;AO:Luanda;AR:Buenos Aires;AM:Yerevan;AU:Canberra;AT:Vienna;AZ:Baku;BS:Nassau;BH:Manama;BD:Dhaka;BB:Bridgetown;" +
        "BY:Minsk;BE:Brussels;BZ:Belmopan;BJ:Porto-Novo;BT:Thimphu;BO:La Paz;BA:Sarajevo;BW:Gaborone;BR:Brasilia;BN:Bandar Seri Begawan;BG:Sofia;BF:Ouagadougou;BI:Gitega;" +
        "KH:Phnom Penh;CM:Yaounde;CA:Ottawa;CL:Santiago;CN:Beijing;CO:Bogota;CR:San Jose (Costa Rica);HR:Zagreb;CU:Havana;CY:Nicosia;CZ:Prague;CD:Kinshasa;DK:Copenhagen;" +
        "DO:Santo Domingo;EC:Quito;EG:Cairo;SV:San Salvador;EE:Tallinn;ER:Asmara;ET:Addis Ababa;FJ:Suva;FI:Helsinki;FR:Paris;GE:Tbilisi;DE:Berlin;GH:Accra;GR:Athens;" +
        "GT:Guatemala City;HT:Port-au-Prince;HN:Tegucigalpa;HK:Hong Kong;HU:Budapest;IS:Reykjavik;IN:New Delhi;ID:Jakarta;IR:Tehran;IQ:Baghdad;IE:Dublin;IL:Jerusalem;IT:Rome;" +
        "CI:Yamoussoukro;JM:Kingston;JP:Tokyo;JO:Amman;KZ:Astana;KE:Nairobi;KW:Kuwait City;KG:Bishkek;LA:Vientiane;LV:Riga;LB:Beirut;LY:Tripoli;LT:Vilnius;LU:Luxembourg;" +
        "MG:Antananarivo;MY:Kuala Lumpur;MV:Male;ML:Bamako;MT:Valletta;MX:Mexico City;MD:Chisinau;MC:Monaco;MN:Ulaanbaatar;ME:Podgorica;MA:Rabat;MZ:Maputo;MM:Naypyidaw;" +
        "NA:Windhoek;NP:Kathmandu;NL:Amsterdam;NZ:Wellington;NI:Managua;NE:Niamey;NG:Abuja;KP:Pyongyang;MK:Skopje;NO:Oslo;OM:Muscat;PK:Islamabad;PA:Panama City;" +
        "PG:Port Moresby;PY:Asuncion;PE:Lima;PH:Manila;PL:Warsaw;PT:Lisbon;PR:San Juan;QA:Doha;RO:Bucharest;RU:Moscow;RW:Kigali;SA:Riyadh;SN:Dakar;RS:Belgrade;SG:Singapore;" +
        "SK:Bratislava;SI:Ljubljana;SO:Mogadishu;ZA:Pretoria;KR:Seoul;SS:Juba;ES:Madrid;LK:Colombo;SD:Khartoum;SE:Stockholm;CH:Bern;SY:Damascus;TW:Taipei;TJ:Dushanbe;" +
        "TZ:Dodoma;TH:Bangkok;TG:Lome;TT:Port of Spain;TN:Tunis;TR:Ankara;TM:Ashgabat;UG:Kampala;UA:Kyiv;AE:Abu Dhabi;GB:London;US:Washington;UY:Montevideo;UZ:Tashkent;" +
        "VE:Caracas;VN:Hanoi;YE:Sanaa;ZM:Lusaka;ZW:Harare;GL:Nuuk";

    static readonly Lazy<(Dictionary<string, Place> Regions, Dictionary<string, Place> Cities, Dictionary<string, string> Capitals)> BuiltIn = new(Load);

    static (Dictionary<string, Place>, Dictionary<string, Place>, Dictionary<string, string>) Load()
    {
        var regions = new Dictionary<string, Place>(StringComparer.OrdinalIgnoreCase);
        var parts = Regions.Split(';');
        for (int i = 0; i < parts.Length; i++)
        {
            var f = parts[i].Split('|');
            var cc = RegionCountry(i);
            var name = f[0];
            var p = new Place(name, Places.CountryName(cc), D(f[1]), D(f[2]), f[3], cc, "region", 0);
            regions[name] = p;
            if (name.EndsWith(" State", StringComparison.Ordinal)) regions.TryAdd(name[..^6] + " state", p);
        }
        var cities = new Dictionary<string, Place>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in Cities.Split(';'))
        {
            var f = c.Split('|');
            var name = f[0].Replace(" (Costa Rica)", "");
            cities.TryAdd(f[0], new Place(name, Places.CountryName(f[4]), D(f[1]), D(f[2]), f[3], f[4], "city", 0));
        }
        var capitals = Capitals.Split(';').Select(x => x.Split(':')).ToDictionary(x => x[0], x => x[1]);
        return (regions, cities, capitals);
    }

    static double D(string s) => double.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);

    static GeoPlace ToGeo(Place p, string lookup, string? label = null) =>
        new(label ?? p.Name, p.Detail, p.Lat, p.Lon, p.Tz, p.Country) { Lookup = lookup };

    // ───────── the GeoNames pack ─────────

    sealed class Pack
    {
        public readonly Dictionary<string, List<Place>> ByName = new(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, string> Admin1 = new(StringComparer.OrdinalIgnoreCase); // "US.OH" → "Ohio"
        public readonly Dictionary<string, string> Admin1ByName = new(StringComparer.OrdinalIgnoreCase); // "ohio" / "oh" (US, CA, AU) → "US.OH"
        public int Count;
    }

    static readonly ConcurrentDictionary<string, Lazy<Pack?>> Packs = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Whether the places pack is in <paramref name="folder"/>.</summary>
    public static bool PackInstalled(string? folder) => folder is not null && File.Exists(Path.Combine(folder, CitiesFile));

    /// <summary>Forgets a loaded pack (after it was downloaded again or removed).</summary>
    public static void Forget(string folder) => Packs.TryRemove(folder, out _);

    /// <summary>How many towns the pack knows (0 when it isn't there).</summary>
    public static int PackCount(string? folder) => folder is null ? 0 : LoadPack(folder)?.Count ?? 0;

    static Pack? LoadPack(string folder) => Packs.GetOrAdd(folder, f => new Lazy<Pack?>(() => ReadPack(f))).Value;

    static Pack? ReadPack(string folder)
    {
        var cities = Path.Combine(folder, CitiesFile);
        if (!File.Exists(cities)) return null;
        var pack = new Pack();
        try
        {
            var admin = Path.Combine(folder, Admin1File);
            if (File.Exists(admin))
                foreach (var line in File.ReadLines(admin, Encoding.UTF8))
                {
                    var f = line.Split('\t');
                    if (f.Length < 3) continue;
                    pack.Admin1[f[0]] = f[2].Length > 0 ? f[2] : f[1];
                    var cc = f[0].Split('.')[0];
                    if (cc is "US" or "CA" or "AU" or "GB" or "IN" or "DE" or "MX" or "BR")
                    {
                        pack.Admin1ByName.TryAdd(cc + ":" + f[1], f[0]);
                        pack.Admin1ByName.TryAdd(cc + ":" + f[2], f[0]);
                    }
                }
            foreach (var line in File.ReadLines(cities, Encoding.UTF8))
            {
                // geonameid, name, asciiname, alternatenames, lat, lon, class, code, country, cc2, admin1, admin2, admin3, admin4, population, elevation, dem, timezone, modified
                var f = line.Split('\t');
                if (f.Length < 18) continue;
                if (!double.TryParse(f[4], NumberStyles.Float, CultureInfo.InvariantCulture, out var lat) || !double.TryParse(f[5], NumberStyles.Float, CultureInfo.InvariantCulture, out var lon)) continue;
                long.TryParse(f[14], NumberStyles.Integer, CultureInfo.InvariantCulture, out var pop);
                var cc = f[8];
                var adminName = pack.Admin1.TryGetValue(cc + "." + f[10], out var an) ? an : "";
                var detail = string.Join(", ", new[] { adminName, Places.CountryName(cc) }.Where(x => x.Length > 0));
                var p = new Place(f[1], detail, lat, lon, f[17], cc, "city:" + cc + "." + f[10], pop);
                Add(f[1], p);
                if (!string.Equals(f[2], f[1], StringComparison.OrdinalIgnoreCase)) Add(f[2], p);
                pack.Count++;
            }
            foreach (var list in pack.ByName.Values) list.Sort((a, b) => b.Population.CompareTo(a.Population));
            void Add(string name, Place p)
            {
                if (!pack.ByName.TryGetValue(name, out var list)) pack.ByName[name] = list = new List<Place>(1);
                list.Add(p);
            }
            return pack.Count > 0 ? pack : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    // ───────── lookups ─────────

    /// <summary>
    /// A place by name ("Ohio", "Paris", "Columbus, OH", "Japan"), from the built-in list and, when
    /// <paramref name="folder"/> has it, the places pack. Null when unknown. In English-US settings "Georgia" is the state.
    /// </summary>
    public static GeoPlace? Find(string name, string? folder = null, string? culture = null)
    {
        name = name.Trim().Trim('.', ',', '?', '!').Trim();
        if (name.StartsWith("the ", StringComparison.OrdinalIgnoreCase)) name = name[4..];
        if (name.Length < 2) return null;
        var (regions, cities, capitals) = BuiltIn.Value;
        var comma = name.IndexOf(',');
        var head = comma > 0 ? name[..comma].Trim() : name;
        var hint = comma > 0 ? name[(comma + 1)..].Trim() : "";
        var pack = folder is null ? null : LoadPack(folder);

        // "Georgia": the country, except for US English users (who mean the state).
        bool usFirst = culture is null || culture.Equals("en-US", StringComparison.OrdinalIgnoreCase);
        if (hint.Length == 0 && regions.TryGetValue(head, out var region) && (usFirst || Places.FindCountry(head) is null))
            return ToGeo(region, "offline");
        if (hint.Length == 0 && Places.Countries.TryGetValue(head.ToLowerInvariant(), out var code) && !cities.ContainsKey(head)
            && capitals.TryGetValue(code, out var capital) && cities.TryGetValue(capital, out var cap))
            return ToGeo(cap, "offline", $"{cap.Name} (capital of {Places.CountryName(code)})");
        if (hint.Length == 0 && regions.TryGetValue(head, out var region2)) return ToGeo(region2, "offline");

        // A town: the pack (most populous match, honouring "Columbus, OH" / "Paris, France"), else the built-in list.
        if (pack is not null && pack.ByName.TryGetValue(head, out var candidates) && candidates.Count > 0)
        {
            var best = candidates[0];
            if (hint.Length > 0)
            {
                var cc = Places.FindCountry(hint)?.Code ?? (hint.Length == 2 && Places.CountryNames.ContainsKey(hint.ToUpperInvariant()) && !IsStateCode(pack, hint) ? hint.ToUpperInvariant() : null);
                string? admin = null;
                foreach (var c in new[] { "US", "CA", "AU", "GB", "IN", "DE", "MX", "BR" })
                    if (pack.Admin1ByName.TryGetValue(c + ":" + hint, out var a)) { admin = a; break; }
                if (admin is null && hint.Length == 2) admin = "US." + hint.ToUpperInvariant();
                best = candidates.FirstOrDefault(p => admin is not null && p.Kind == "city:" + admin)
                    ?? candidates.FirstOrDefault(p => cc is not null && p.Country == cc)
                    ?? candidates.FirstOrDefault(p => p.Detail.Contains(hint, StringComparison.OrdinalIgnoreCase))
                    ?? best;
            }
            return ToGeo(best, "geonames");
        }
        if (cities.TryGetValue(head, out var city)) return ToGeo(city, "offline");
        if (hint.Length > 0) return Find(head, folder, culture);
        return null;
    }

    /// <summary>Everything in the built-in list (no places pack): the cities, then the states and provinces.</summary>
    public static IReadOnlyList<GeoPlace> BuiltInPlaces() =>
        BuiltIn.Value.Cities.Values.Concat(BuiltIn.Value.Regions.Values).Distinct().Select(p => ToGeo(p, "offline")).ToList();

    /// <summary>Whether the built-in list has a city of this name.</summary>
    public static bool IsCity(string name) => BuiltIn.Value.Cities.ContainsKey(name);

    static bool IsStateCode(Pack pack, string hint) => pack.Admin1.ContainsKey("US." + hint.ToUpperInvariant());

    /// <summary>
    /// A city standing for this PC's time zone ("America/New_York" → New York), for "what time is sunrise tomorrow?" when
    /// no home place is set. Null when the zone has no city here.
    /// </summary>
    public static GeoPlace? ForTimeZone(TimeZoneInfo zone)
    {
        var (_, cities, _) = BuiltIn.Value;
        string? iana = zone.Id.Contains('/') ? zone.Id : TimeZoneInfo.TryConvertWindowsIdToIanaId(zone.Id, out var i) ? i : null;
        if (iana is not null)
        {
            // The zone's own city first ("America/New_York" → New York), else the first city in that zone.
            var own = iana.Split('/').Last().Replace('_', ' ');
            if (cities.TryGetValue(own, out var c)) return ToGeo(c, "timezone");
            if (cities.Values.FirstOrDefault(x => x.Tz == iana) is { } inZone) return ToGeo(inZone, "timezone");
        }
        // Else a city whose zone keeps the same time all year ("Local", custom zones, renamed ones).
        foreach (var x in cities.Values)
        {
            var z = Calendar.TimeZoneMap.Find(x.Tz);
            if (z is not null && z.BaseUtcOffset == zone.BaseUtcOffset && z.HasSameRules(zone)) return ToGeo(x, "timezone");
        }
        foreach (var x in cities.Values)
        {
            var z = Calendar.TimeZoneMap.Find(x.Tz);
            if (z is not null && z.GetUtcOffset(DateTime.UtcNow) == zone.GetUtcOffset(DateTime.UtcNow) && z.GetUtcOffset(DateTime.UtcNow.AddMonths(6)) == zone.GetUtcOffset(DateTime.UtcNow.AddMonths(6))) return ToGeo(x, "timezone");
        }
        return null;
    }

    /// <summary>Reads GeoNames' cities15000.zip and keeps its text file (checked: a zip with that file, tens of thousands of rows).</summary>
    public static int InstallCitiesZip(string zipPath, string folder)
    {
        Directory.CreateDirectory(folder);
        using var zip = ZipFile.OpenRead(zipPath);
        var entry = zip.Entries.FirstOrDefault(e => e.Name == CitiesFile) ?? throw new InvalidDataException("The download doesn't contain " + CitiesFile + ".");
        if (entry.Length is < 1_000_000 or > 200_000_000) throw new InvalidDataException("The places list is an unexpected size.");
        var tmp = Path.Combine(folder, CitiesFile + ".tmp");
        entry.ExtractToFile(tmp, overwrite: true);
        int rows = 0;
        foreach (var line in File.ReadLines(tmp, Encoding.UTF8))
            if (line.Split('\t').Length >= 18) rows++;
        if (rows < 10_000) { File.Delete(tmp); throw new InvalidDataException("The places list looks damaged (only " + rows + " rows)."); }
        File.Move(tmp, Path.Combine(folder, CitiesFile), overwrite: true);
        Forget(folder);
        return rows;
    }
}
