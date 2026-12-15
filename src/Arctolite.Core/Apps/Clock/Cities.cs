namespace Arctolite.Core.Apps.Clock;

/// <summary>A city for the world clock with its IANA time zone ("Europe/Paris").</summary>
public sealed record City(string Name, string Country, string Zone)
{
    public string Id => Name + ", " + Country;

    /// <summary>The time zone (IANA names work on Windows 10 1903+ through ICU; Windows names are tried as well).</summary>
    public TimeZoneInfo? TimeZone()
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById(Zone); } catch { }
        try { if (TimeZoneInfo.TryConvertIanaIdToWindowsId(Zone, out var win)) return TimeZoneInfo.FindSystemTimeZoneById(win); } catch { }
        return null;
    }
}

/// <summary>About 400 major cities and their time zones, for the world clock's search.</summary>
public static class Cities
{
    public static IReadOnlyList<City> All { get; } = Load();

    /// <summary>Cities whose name or country starts with (or contains) the text, best matches first.</summary>
    public static List<City> Search(string text, int max = 200)
    {
        text = text.Trim();
        if (text.Length == 0) return All.Take(max).ToList();
        return All
            .Select(c => (c, score: c.Name.StartsWith(text, StringComparison.CurrentCultureIgnoreCase) ? 0
                : c.Name.Contains(text, StringComparison.CurrentCultureIgnoreCase) ? 1
                : c.Country.StartsWith(text, StringComparison.CurrentCultureIgnoreCase) ? 2
                : c.Country.Contains(text, StringComparison.CurrentCultureIgnoreCase) || c.Zone.Contains(text, StringComparison.OrdinalIgnoreCase) ? 3 : -1))
            .Where(x => x.score >= 0)
            .OrderBy(x => x.score).ThenBy(x => x.c.Name, StringComparer.CurrentCulture)
            .Take(max).Select(x => x.c).ToList();
    }

    public static City? Find(string id) => All.FirstOrDefault(c => c.Id == id);

    static List<City> Load()
    {
        var list = new List<City>();
        foreach (var line in Data.Split('\n'))
        {
            var p = line.Trim().Split('|');
            if (p.Length == 3) list.Add(new City(p[0], p[1], p[2]));
        }
        list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCulture));
        return list;
    }

    const string Data = @"
Abidjan|Côte d'Ivoire|Africa/Abidjan
Abu Dhabi|United Arab Emirates|Asia/Dubai
Abuja|Nigeria|Africa/Lagos
Accra|Ghana|Africa/Accra
Adelaide|Australia|Australia/Adelaide
Addis Ababa|Ethiopia|Africa/Addis_Ababa
Ahmedabad|India|Asia/Kolkata
Algiers|Algeria|Africa/Algiers
Almaty|Kazakhstan|Asia/Almaty
Amman|Jordan|Asia/Amman
Amsterdam|Netherlands|Europe/Amsterdam
Anchorage|United States|America/Anchorage
Andorra la Vella|Andorra|Europe/Andorra
Ankara|Türkiye|Europe/Istanbul
Antananarivo|Madagascar|Indian/Antananarivo
Apia|Samoa|Pacific/Apia
Ashgabat|Turkmenistan|Asia/Ashgabat
Asmara|Eritrea|Africa/Asmara
Astana|Kazakhstan|Asia/Almaty
Asunción|Paraguay|America/Asuncion
Athens|Greece|Europe/Athens
Atlanta|United States|America/New_York
Auckland|New Zealand|Pacific/Auckland
Austin|United States|America/Chicago
Baghdad|Iraq|Asia/Baghdad
Baku|Azerbaijan|Asia/Baku
Bali|Indonesia|Asia/Makassar
Baltimore|United States|America/New_York
Bamako|Mali|Africa/Bamako
Bangalore|India|Asia/Kolkata
Bangkok|Thailand|Asia/Bangkok
Bangui|Central African Republic|Africa/Bangui
Banjul|Gambia|Africa/Banjul
Barcelona|Spain|Europe/Madrid
Basel|Switzerland|Europe/Zurich
Beijing|China|Asia/Shanghai
Beirut|Lebanon|Asia/Beirut
Belfast|United Kingdom|Europe/London
Belgrade|Serbia|Europe/Belgrade
Belize City|Belize|America/Belize
Belo Horizonte|Brazil|America/Sao_Paulo
Bergen|Norway|Europe/Oslo
Berlin|Germany|Europe/Berlin
Bern|Switzerland|Europe/Zurich
Birmingham|United Kingdom|Europe/London
Bishkek|Kyrgyzstan|Asia/Bishkek
Bissau|Guinea-Bissau|Africa/Bissau
Bogotá|Colombia|America/Bogota
Boise|United States|America/Boise
Bologna|Italy|Europe/Rome
Bordeaux|France|Europe/Paris
Boston|United States|America/New_York
Bratislava|Slovakia|Europe/Bratislava
Brasília|Brazil|America/Sao_Paulo
Brazzaville|Congo|Africa/Brazzaville
Bridgetown|Barbados|America/Barbados
Brisbane|Australia|Australia/Brisbane
Bristol|United Kingdom|Europe/London
Brno|Czechia|Europe/Prague
Brussels|Belgium|Europe/Brussels
Bucharest|Romania|Europe/Bucharest
Budapest|Hungary|Europe/Budapest
Buenos Aires|Argentina|America/Argentina/Buenos_Aires
Bujumbura|Burundi|Africa/Bujumbura
Busan|South Korea|Asia/Seoul
Cairo|Egypt|Africa/Cairo
Calgary|Canada|America/Edmonton
Cali|Colombia|America/Bogota
Canberra|Australia|Australia/Sydney
Cancún|Mexico|America/Cancun
Cape Town|South Africa|Africa/Johannesburg
Caracas|Venezuela|America/Caracas
Cardiff|United Kingdom|Europe/London
Casablanca|Morocco|Africa/Casablanca
Cayenne|French Guiana|America/Cayenne
Cebu|Philippines|Asia/Manila
Charlotte|United States|America/New_York
Chengdu|China|Asia/Shanghai
Chennai|India|Asia/Kolkata
Chicago|United States|America/Chicago
Chișinău|Moldova|Europe/Chisinau
Chittagong|Bangladesh|Asia/Dhaka
Chongqing|China|Asia/Shanghai
Christchurch|New Zealand|Pacific/Auckland
Cincinnati|United States|America/New_York
Cleveland|United States|America/New_York
Cologne|Germany|Europe/Berlin
Colombo|Sri Lanka|Asia/Colombo
Columbus|United States|America/New_York
Conakry|Guinea|Africa/Conakry
Copenhagen|Denmark|Europe/Copenhagen
Córdoba|Argentina|America/Argentina/Cordoba
Cork|Ireland|Europe/Dublin
Curitiba|Brazil|America/Sao_Paulo
Dakar|Senegal|Africa/Dakar
Dallas|United States|America/Chicago
Damascus|Syria|Asia/Damascus
Dar es Salaam|Tanzania|Africa/Dar_es_Salaam
Darwin|Australia|Australia/Darwin
Davao|Philippines|Asia/Manila
Delhi|India|Asia/Kolkata
Denver|United States|America/Denver
Detroit|United States|America/Detroit
Dhaka|Bangladesh|Asia/Dhaka
Dili|Timor-Leste|Asia/Dili
Djibouti|Djibouti|Africa/Djibouti
Doha|Qatar|Asia/Qatar
Dortmund|Germany|Europe/Berlin
Douala|Cameroon|Africa/Douala
Dresden|Germany|Europe/Berlin
Dubai|United Arab Emirates|Asia/Dubai
Dublin|Ireland|Europe/Dublin
Durban|South Africa|Africa/Johannesburg
Dushanbe|Tajikistan|Asia/Dushanbe
Düsseldorf|Germany|Europe/Berlin
Edinburgh|United Kingdom|Europe/London
Edmonton|Canada|America/Edmonton
El Paso|United States|America/Denver
Faisalabad|Pakistan|Asia/Karachi
Fiji|Fiji|Pacific/Fiji
Florence|Italy|Europe/Rome
Fortaleza|Brazil|America/Fortaleza
Frankfurt|Germany|Europe/Berlin
Freetown|Sierra Leone|Africa/Freetown
Fukuoka|Japan|Asia/Tokyo
Funchal|Portugal|Atlantic/Madeira
Gaborone|Botswana|Africa/Gaborone
Galápagos|Ecuador|Pacific/Galapagos
Gdańsk|Poland|Europe/Warsaw
Geneva|Switzerland|Europe/Zurich
Genoa|Italy|Europe/Rome
Georgetown|Guyana|America/Guyana
Glasgow|United Kingdom|Europe/London
Gothenburg|Sweden|Europe/Stockholm
Guadalajara|Mexico|America/Mexico_City
Guangzhou|China|Asia/Shanghai
Guatemala City|Guatemala|America/Guatemala
Guayaquil|Ecuador|America/Guayaquil
Halifax|Canada|America/Halifax
Hamburg|Germany|Europe/Berlin
Hamilton|Bermuda|Atlantic/Bermuda
Hangzhou|China|Asia/Shanghai
Hanoi|Vietnam|Asia/Bangkok
Harare|Zimbabwe|Africa/Harare
Havana|Cuba|America/Havana
Helsinki|Finland|Europe/Helsinki
Hiroshima|Japan|Asia/Tokyo
Ho Chi Minh City|Vietnam|Asia/Ho_Chi_Minh
Hobart|Australia|Australia/Hobart
Hong Kong|China|Asia/Hong_Kong
Honiara|Solomon Islands|Pacific/Guadalcanal
Honolulu|United States|Pacific/Honolulu
Houston|United States|America/Chicago
Hyderabad|India|Asia/Kolkata
Indianapolis|United States|America/Indiana/Indianapolis
Irkutsk|Russia|Asia/Irkutsk
Islamabad|Pakistan|Asia/Karachi
Istanbul|Türkiye|Europe/Istanbul
Izmir|Türkiye|Europe/Istanbul
Jacksonville|United States|America/New_York
Jaipur|India|Asia/Kolkata
Jakarta|Indonesia|Asia/Jakarta
Jeddah|Saudi Arabia|Asia/Riyadh
Jerusalem|Israel|Asia/Jerusalem
Johannesburg|South Africa|Africa/Johannesburg
Juba|South Sudan|Africa/Juba
Kabul|Afghanistan|Asia/Kabul
Kaliningrad|Russia|Europe/Kaliningrad
Kampala|Uganda|Africa/Kampala
Kansas City|United States|America/Chicago
Karachi|Pakistan|Asia/Karachi
Kathmandu|Nepal|Asia/Kathmandu
Kazan|Russia|Europe/Moscow
Khartoum|Sudan|Africa/Khartoum
Kigali|Rwanda|Africa/Kigali
Kingston|Jamaica|America/Jamaica
Kinshasa|DR Congo|Africa/Kinshasa
Kiritimati|Kiribati|Pacific/Kiritimati
Kolkata|India|Asia/Kolkata
Kraków|Poland|Europe/Warsaw
Krasnoyarsk|Russia|Asia/Krasnoyarsk
Kuala Lumpur|Malaysia|Asia/Kuala_Lumpur
Kuwait City|Kuwait|Asia/Kuwait
Kyiv|Ukraine|Europe/Kyiv
Kyoto|Japan|Asia/Tokyo
La Paz|Bolivia|America/La_Paz
Lagos|Nigeria|Africa/Lagos
Lahore|Pakistan|Asia/Karachi
Las Palmas|Spain|Atlantic/Canary
Las Vegas|United States|America/Los_Angeles
Leeds|United Kingdom|Europe/London
Leipzig|Germany|Europe/Berlin
Libreville|Gabon|Africa/Libreville
Lilongwe|Malawi|Africa/Blantyre
Lima|Peru|America/Lima
Lisbon|Portugal|Europe/Lisbon
Liverpool|United Kingdom|Europe/London
Ljubljana|Slovenia|Europe/Ljubljana
Lomé|Togo|Africa/Lome
London|United Kingdom|Europe/London
Los Angeles|United States|America/Los_Angeles
Louisville|United States|America/Kentucky/Louisville
Luanda|Angola|Africa/Luanda
Lusaka|Zambia|Africa/Lusaka
Luxembourg|Luxembourg|Europe/Luxembourg
Lviv|Ukraine|Europe/Kyiv
Lyon|France|Europe/Paris
Macau|China|Asia/Macau
Madrid|Spain|Europe/Madrid
Magadan|Russia|Asia/Magadan
Majuro|Marshall Islands|Pacific/Majuro
Malabo|Equatorial Guinea|Africa/Malabo
Malé|Maldives|Indian/Maldives
Managua|Nicaragua|America/Managua
Manama|Bahrain|Asia/Bahrain
Manchester|United Kingdom|Europe/London
Manila|Philippines|Asia/Manila
Maputo|Mozambique|Africa/Maputo
Marrakesh|Morocco|Africa/Casablanca
Marseille|France|Europe/Paris
Maseru|Lesotho|Africa/Maseru
Mecca|Saudi Arabia|Asia/Riyadh
Medan|Indonesia|Asia/Jakarta
Medellín|Colombia|America/Bogota
Melbourne|Australia|Australia/Melbourne
Memphis|United States|America/Chicago
Mexico City|Mexico|America/Mexico_City
Miami|United States|America/New_York
Milan|Italy|Europe/Rome
Milwaukee|United States|America/Chicago
Minneapolis|United States|America/Chicago
Minsk|Belarus|Europe/Minsk
Mogadishu|Somalia|Africa/Mogadishu
Mombasa|Kenya|Africa/Nairobi
Monaco|Monaco|Europe/Monaco
Monrovia|Liberia|Africa/Monrovia
Monterrey|Mexico|America/Monterrey
Montevideo|Uruguay|America/Montevideo
Montreal|Canada|America/Toronto
Moscow|Russia|Europe/Moscow
Mumbai|India|Asia/Kolkata
Munich|Germany|Europe/Berlin
Muscat|Oman|Asia/Muscat
N'Djamena|Chad|Africa/Ndjamena
Nagoya|Japan|Asia/Tokyo
Nairobi|Kenya|Africa/Nairobi
Nanjing|China|Asia/Shanghai
Naples|Italy|Europe/Rome
Nashville|United States|America/Chicago
Nassau|Bahamas|America/Nassau
Naypyidaw|Myanmar|Asia/Yangon
New Orleans|United States|America/Chicago
New York|United States|America/New_York
Niamey|Niger|Africa/Niamey
Nice|France|Europe/Paris
Nicosia|Cyprus|Asia/Nicosia
Nouakchott|Mauritania|Africa/Nouakchott
Nouméa|New Caledonia|Pacific/Noumea
Novosibirsk|Russia|Asia/Novosibirsk
Nuku'alofa|Tonga|Pacific/Tongatapu
Nuuk|Greenland|America/Nuuk
Oakland|United States|America/Los_Angeles
Odesa|Ukraine|Europe/Kyiv
Oklahoma City|United States|America/Chicago
Omaha|United States|America/Chicago
Omsk|Russia|Asia/Omsk
Osaka|Japan|Asia/Tokyo
Oslo|Norway|Europe/Oslo
Ottawa|Canada|America/Toronto
Ouagadougou|Burkina Faso|Africa/Ouagadougou
Palermo|Italy|Europe/Rome
Palma|Spain|Europe/Madrid
Panama City|Panama|America/Panama
Papeete|French Polynesia|Pacific/Tahiti
Paramaribo|Suriname|America/Paramaribo
Paris|France|Europe/Paris
Perth|Australia|Australia/Perth
Philadelphia|United States|America/New_York
Phnom Penh|Cambodia|Asia/Phnom_Penh
Phoenix|United States|America/Phoenix
Pittsburgh|United States|America/New_York
Podgorica|Montenegro|Europe/Podgorica
Port Louis|Mauritius|Indian/Mauritius
Port Moresby|Papua New Guinea|Pacific/Port_Moresby
Port of Spain|Trinidad and Tobago|America/Port_of_Spain
Port-au-Prince|Haiti|America/Port-au-Prince
Portland|United States|America/Los_Angeles
Porto|Portugal|Europe/Lisbon
Porto Alegre|Brazil|America/Sao_Paulo
Prague|Czechia|Europe/Prague
Praia|Cape Verde|Atlantic/Cape_Verde
Pretoria|South Africa|Africa/Johannesburg
Pristina|Kosovo|Europe/Belgrade
Puerto Vallarta|Mexico|America/Mexico_City
Pune|India|Asia/Kolkata
Punta Arenas|Chile|America/Punta_Arenas
Pyongyang|North Korea|Asia/Pyongyang
Québec City|Canada|America/Toronto
Quito|Ecuador|America/Guayaquil
Rabat|Morocco|Africa/Casablanca
Raleigh|United States|America/New_York
Rarotonga|Cook Islands|Pacific/Rarotonga
Recife|Brazil|America/Recife
Regina|Canada|America/Regina
Reykjavík|Iceland|Atlantic/Reykjavik
Riga|Latvia|Europe/Riga
Rio de Janeiro|Brazil|America/Sao_Paulo
Riyadh|Saudi Arabia|Asia/Riyadh
Rome|Italy|Europe/Rome
Rosario|Argentina|America/Argentina/Buenos_Aires
Rotterdam|Netherlands|Europe/Amsterdam
Sacramento|United States|America/Los_Angeles
Saint Petersburg|Russia|Europe/Moscow
Salt Lake City|United States|America/Denver
Salvador|Brazil|America/Bahia
Salzburg|Austria|Europe/Vienna
Samara|Russia|Europe/Samara
San Antonio|United States|America/Chicago
San Diego|United States|America/Los_Angeles
San Francisco|United States|America/Los_Angeles
San José|Costa Rica|America/Costa_Rica
San Jose|United States|America/Los_Angeles
San Juan|Puerto Rico|America/Puerto_Rico
San Salvador|El Salvador|America/El_Salvador
Sana'a|Yemen|Asia/Aden
Santiago|Chile|America/Santiago
Santo Domingo|Dominican Republic|America/Santo_Domingo
São Paulo|Brazil|America/Sao_Paulo
Sapporo|Japan|Asia/Tokyo
Sarajevo|Bosnia and Herzegovina|Europe/Sarajevo
Seattle|United States|America/Los_Angeles
Seoul|South Korea|Asia/Seoul
Seville|Spain|Europe/Madrid
Shanghai|China|Asia/Shanghai
Shenzhen|China|Asia/Shanghai
Singapore|Singapore|Asia/Singapore
Skopje|North Macedonia|Europe/Skopje
Sofia|Bulgaria|Europe/Sofia
St. John's|Canada|America/St_Johns
St. Louis|United States|America/Chicago
Stockholm|Sweden|Europe/Stockholm
Strasbourg|France|Europe/Paris
Stuttgart|Germany|Europe/Berlin
Surabaya|Indonesia|Asia/Jakarta
Suva|Fiji|Pacific/Fiji
Sydney|Australia|Australia/Sydney
Taipei|Taiwan|Asia/Taipei
Tallinn|Estonia|Europe/Tallinn
Tampa|United States|America/New_York
Tashkent|Uzbekistan|Asia/Tashkent
Tbilisi|Georgia|Asia/Tbilisi
Tegucigalpa|Honduras|America/Tegucigalpa
Tehran|Iran|Asia/Tehran
Tel Aviv|Israel|Asia/Jerusalem
Thessaloniki|Greece|Europe/Athens
Thimphu|Bhutan|Asia/Thimphu
Tianjin|China|Asia/Shanghai
Tijuana|Mexico|America/Tijuana
Tirana|Albania|Europe/Tirane
Tokyo|Japan|Asia/Tokyo
Toronto|Canada|America/Toronto
Toulouse|France|Europe/Paris
Tripoli|Libya|Africa/Tripoli
Tromsø|Norway|Europe/Oslo
Tunis|Tunisia|Africa/Tunis
Turin|Italy|Europe/Rome
Ulaanbaatar|Mongolia|Asia/Ulaanbaatar
Valencia|Spain|Europe/Madrid
Valletta|Malta|Europe/Malta
Vancouver|Canada|America/Vancouver
Venice|Italy|Europe/Rome
Victoria|Seychelles|Indian/Mahe
Vienna|Austria|Europe/Vienna
Vientiane|Laos|Asia/Vientiane
Vilnius|Lithuania|Europe/Vilnius
Vladivostok|Russia|Asia/Vladivostok
Warsaw|Poland|Europe/Warsaw
Washington, D.C.|United States|America/New_York
Wellington|New Zealand|Pacific/Auckland
Windhoek|Namibia|Africa/Windhoek
Winnipeg|Canada|America/Winnipeg
Wrocław|Poland|Europe/Warsaw
Wuhan|China|Asia/Shanghai
Xi'an|China|Asia/Shanghai
Yakutsk|Russia|Asia/Yakutsk
Yangon|Myanmar|Asia/Yangon
Yaoundé|Cameroon|Africa/Douala
Yekaterinburg|Russia|Asia/Yekaterinburg
Yerevan|Armenia|Asia/Yerevan
Yokohama|Japan|Asia/Tokyo
Zagreb|Croatia|Europe/Zagreb
Zanzibar|Tanzania|Africa/Dar_es_Salaam
Zürich|Switzerland|Europe/Zurich
Aberdeen|United Kingdom|Europe/London
Acapulco|Mexico|America/Mexico_City
Agra|India|Asia/Kolkata
Albuquerque|United States|America/Denver
Alexandria|Egypt|Africa/Cairo
Alicante|Spain|Europe/Madrid
Antwerp|Belgium|Europe/Brussels
Aruba|Aruba|America/Aruba
Azores|Portugal|Atlantic/Azores
Bahía Blanca|Argentina|America/Argentina/Buenos_Aires
Bandung|Indonesia|Asia/Jakarta
Bilbao|Spain|Europe/Madrid
Bonn|Germany|Europe/Berlin
Bremen|Germany|Europe/Berlin
Cagliari|Italy|Europe/Rome
Cambridge|United Kingdom|Europe/London
Charleston|United States|America/New_York
Chiang Mai|Thailand|Asia/Bangkok
Coimbra|Portugal|Europe/Lisbon
Da Nang|Vietnam|Asia/Bangkok
Dalian|China|Asia/Shanghai
Eindhoven|Netherlands|Europe/Amsterdam
Fairbanks|United States|America/Anchorage
Goa|India|Asia/Kolkata
Granada|Spain|Europe/Madrid
Graz|Austria|Europe/Vienna
Hanover|Germany|Europe/Berlin
Harbin|China|Asia/Shanghai
Hartford|United States|America/New_York
Heidelberg|Germany|Europe/Berlin
Ibiza|Spain|Europe/Madrid
Innsbruck|Austria|Europe/Vienna
Jaffna|Sri Lanka|Asia/Colombo
Juneau|United States|America/Juneau
Kandy|Sri Lanka|Asia/Colombo
Kaohsiung|Taiwan|Asia/Taipei
Kobe|Japan|Asia/Tokyo
Kochi|India|Asia/Kolkata
Kota Kinabalu|Malaysia|Asia/Kuching
La Plata|Argentina|America/Argentina/Buenos_Aires
Lausanne|Switzerland|Europe/Zurich
Leicester|United Kingdom|Europe/London
Lille|France|Europe/Paris
Linz|Austria|Europe/Vienna
Lucknow|India|Asia/Kolkata
Lund|Sweden|Europe/Stockholm
Madison|United States|America/Chicago
Málaga|Spain|Europe/Madrid
Malmö|Sweden|Europe/Stockholm
Manaus|Brazil|America/Manaus
Mandalay|Myanmar|Asia/Yangon
Mendoza|Argentina|America/Argentina/Mendoza
Mérida|Mexico|America/Merida
Montpellier|France|Europe/Paris
Murmansk|Russia|Europe/Moscow
Nantes|France|Europe/Paris
Newcastle|United Kingdom|Europe/London
Nizhny Novgorod|Russia|Europe/Moscow
Nuremberg|Germany|Europe/Berlin
Orlando|United States|America/New_York
Oxford|United Kingdom|Europe/London
Penang|Malaysia|Asia/Kuala_Lumpur
Perm|Russia|Asia/Yekaterinburg
Phuket|Thailand|Asia/Bangkok
Poznań|Poland|Europe/Warsaw
Qingdao|China|Asia/Shanghai
Reno|United States|America/Los_Angeles
Rennes|France|Europe/Paris
Rostov-on-Don|Russia|Europe/Moscow
Saskatoon|Canada|America/Regina
Sendai|Japan|Asia/Tokyo
Shiraz|Iran|Asia/Tehran
Siem Reap|Cambodia|Asia/Phnom_Penh
Sochi|Russia|Europe/Moscow
Split|Croatia|Europe/Zagreb
Suzhou|China|Asia/Shanghai
Tampere|Finland|Europe/Helsinki
Tucson|United States|America/Phoenix
Turku|Finland|Europe/Helsinki
Uppsala|Sweden|Europe/Stockholm
Utrecht|Netherlands|Europe/Amsterdam
Verona|Italy|Europe/Rome
Victoria, BC|Canada|America/Vancouver
Volgograd|Russia|Europe/Volgograd
Whitehorse|Canada|America/Whitehorse
Yellowknife|Canada|America/Edmonton
Zaragoza|Spain|Europe/Madrid
Zhengzhou|China|Asia/Shanghai
Hamilton|New Zealand|Pacific/Auckland
Queenstown|New Zealand|Pacific/Auckland
Gold Coast|Australia|Australia/Brisbane
Cairns|Australia|Australia/Brisbane
Alice Springs|Australia|Australia/Darwin
Broome|Australia|Australia/Perth
Lord Howe Island|Australia|Australia/Lord_Howe
Norfolk Island|Australia|Pacific/Norfolk
Chatham Islands|New Zealand|Pacific/Chatham
Easter Island|Chile|Pacific/Easter
Tahiti|French Polynesia|Pacific/Tahiti
Guam|Guam|Pacific/Guam
Palau|Palau|Pacific/Palau
Pago Pago|American Samoa|Pacific/Pago_Pago
Midway|United States|Pacific/Midway
Adak|United States|America/Adak
Saint-Denis|Réunion|Indian/Reunion
Mayotte|Mayotte|Indian/Mayotte
Kerguelen|French Southern Territories|Indian/Kerguelen
McMurdo|Antarctica|Antarctica/McMurdo
Longyearbyen|Svalbard|Arctic/Longyearbyen
Tórshavn|Faroe Islands|Atlantic/Faroe
Stanley|Falkland Islands|Atlantic/Stanley
South Georgia|South Georgia|Atlantic/South_Georgia
Noronha|Brazil|America/Noronha
Marquesas|French Polynesia|Pacific/Marquesas
Gambier Islands|French Polynesia|Pacific/Gambier
Pitcairn|Pitcairn Islands|Pacific/Pitcairn
Tarawa|Kiribati|Pacific/Tarawa
Funafuti|Tuvalu|Pacific/Funafuti
Port Vila|Vanuatu|Pacific/Efate
Eucla|Australia|Australia/Eucla
Kamchatka|Russia|Asia/Kamchatka
Sakhalin|Russia|Asia/Sakhalin
Chita|Russia|Asia/Chita
Barnaul|Russia|Asia/Barnaul
Tomsk|Russia|Asia/Tomsk
Astrakhan|Russia|Europe/Astrakhan
Saratov|Russia|Europe/Saratov
Ulyanovsk|Russia|Europe/Ulyanovsk
Aktobe|Kazakhstan|Asia/Aqtobe
Samarkand|Uzbekistan|Asia/Samarkand
Hovd|Mongolia|Asia/Hovd
Kashgar|China|Asia/Urumqi
Ürümqi|China|Asia/Urumqi
Lhasa|China|Asia/Shanghai
Jayapura|Indonesia|Asia/Jayapura
Makassar|Indonesia|Asia/Makassar
Kuching|Malaysia|Asia/Kuching
Bandar Seri Begawan|Brunei|Asia/Brunei
Gaza|Palestine|Asia/Gaza
Ramallah|Palestine|Asia/Hebron
Erbil|Iraq|Asia/Baghdad
Isfahan|Iran|Asia/Tehran
Mashhad|Iran|Asia/Tehran
Kandahar|Afghanistan|Asia/Kabul
Peshawar|Pakistan|Asia/Karachi
Chandigarh|India|Asia/Kolkata
Varanasi|India|Asia/Kolkata
Kozhikode|India|Asia/Kolkata
Thiruvananthapuram|India|Asia/Kolkata
Nagpur|India|Asia/Kolkata
Surat|India|Asia/Kolkata
Indore|India|Asia/Kolkata
Patna|India|Asia/Kolkata
Bhopal|India|Asia/Kolkata
Visakhapatnam|India|Asia/Kolkata
Sylhet|Bangladesh|Asia/Dhaka
Pokhara|Nepal|Asia/Kathmandu
Port Harcourt|Nigeria|Africa/Lagos
Kano|Nigeria|Africa/Lagos
Ibadan|Nigeria|Africa/Lagos
Kumasi|Ghana|Africa/Accra
Lubumbashi|DR Congo|Africa/Lubumbashi
Bulawayo|Zimbabwe|Africa/Harare
Blantyre|Malawi|Africa/Blantyre
Port Elizabeth|South Africa|Africa/Johannesburg
Tangier|Morocco|Africa/Casablanca
Fez|Morocco|Africa/Casablanca
Oran|Algeria|Africa/Algiers
Benghazi|Libya|Africa/Tripoli
Luxor|Egypt|Africa/Cairo
Sharm el-Sheikh|Egypt|Africa/Cairo
Laayoune|Western Sahara|Africa/El_Aaiun
Victoria Falls|Zimbabwe|Africa/Harare
Arusha|Tanzania|Africa/Dar_es_Salaam
Hargeisa|Somalia|Africa/Mogadishu
Moroni|Comoros|Indian/Comoro
São Tomé|São Tomé and Príncipe|Africa/Sao_Tome
Mbabane|Eswatini|Africa/Mbabane
Porto-Novo|Benin|Africa/Porto-Novo
Cotonou|Benin|Africa/Porto-Novo
";
}
