using Shabpa.Core;

namespace Shabpa.Core;

/// <summary>The animated backdrop a premium theme draws behind the pages (see Kit/ThemeScene.cs).</summary>
public enum Scene { None, Lanterns, Rain, Dunes, Snow, Embers, Tiles, Ink, Prism, Mist, Meteors,
    Persepolis, Cyrus, Christmas, Tactical, Smoke, Shards, Pixels, Invaders, Synth, Petals, Fireflies, Deep, Storm, Galaxy, Orbit, Steam, Yalda, Ripples, Matrix, Shapes, TropicalStorm }

/// <summary>A theme bought with feathers: its own palette, a slow animated scene behind the pages and a price.
/// None of them looks like a free colour theme; they are cosmetic only.</summary>
public sealed record PremiumTheme(string Key, string Fa, string En, string NoteFa, string NoteEn, int Price, Scene Scene, Palette Palette)
{
    public string Name => L.T(Fa, En);
    public string Note => L.T(NoteFa, NoteEn);
    public string OwnedId => Prefix + Key;

    /// <summary>Premium themes sit in the same list as wardrobe parts (RewardsState.Owned) under this prefix.</summary>
    public const string Prefix = "theme:";

    private static PremiumTheme New(string key, string fa, string en, string noteFa, string noteEn, int price, Scene scene, bool light, string spec) =>
        new(key, fa, en, noteFa, noteEn, price, scene, Palette.Build(key, fa, en, light, spec));

    public static readonly IReadOnlyList<PremiumTheme> All =
    [
        New("lanternfest", "جشن فانوس", "Lantern festival", "فانوس‌های کاغذیِ گرم که آرام بالا می‌روند", "Warm paper lanterns drifting slowly upward", 900, Scene.Lanterns, false, """
            Bg=1A0B0B Bg2=33100F Side=210E0D Side2=3D1512 Panel=2B1412 Panel2=371A16 Panel3=482320 Line=5E2F28 Text=FFF1E3 Muted=EBC9B0 Faint=C79F88 Accent=FFB347 Accent1=FF9A2E Accent2=FF5A36 AccentSoft=5A2A12 OnAccent=1F0C00 Gold=FFD27A GoldSoft=45331A Green=7BE0A0 GreenSoft=153E2A Red=FF8A8A RedSoft=4D1D1D RedLine=7F3333 Hero=7A2412 Hero2=8A1F2E Thumb=6B3A30 Glow=FFFFFF Halo=FF7A1F
            """),
        New("rainglass", "پشت شیشه‌ی بارانی", "Rainy window", "باران آرام روی شیشه و شبِ خاکستری‌آبی", "Quiet rain on the glass, a blue-grey night", 700, Scene.Rain, false, """
            Bg=0B1015 Bg2=131C25 Side=0E141A Side2=17222D Panel=141C24 Panel2=1B2530 Panel3=24313F Line=2F3F50 Text=E6EEF5 Muted=A9BACB Faint=8B9DB0 Accent=7FB4D6 Accent1=6AA5CC Accent2=8E9CE0 AccentSoft=1D3A52 OnAccent=06141D Gold=FFC764 GoldSoft=3A2F17 Green=6EE7B7 GreenSoft=0E3A2D Red=FF8A9A RedSoft=45182A RedLine=73283A Hero=1E3A52 Hero2=2A3358 Thumb=3A4D60 Glow=FFFFFF Halo=6AA5CC
            """),
        New("dunes", "کویر شب", "Desert night", "تپه‌های ماسه‌ای زیر آسمان پرستاره", "Sand dunes under a field of stars", 900, Scene.Dunes, false, """
            Bg=16100B Bg2=2A1A10 Side=1B130D Side2=33200F Panel=221811 Panel2=2D2016 Panel3=3B2B1D Line=51392A Text=F8EBD8 Muted=D8C0A0 Faint=B49E82 Accent=E8B86B Accent1=E0A04F Accent2=C8744A AccentSoft=51361A OnAccent=1E1204 Gold=FFD27A GoldSoft=45331A Green=8FDB8F GreenSoft=173A1E Red=FF8A7A RedSoft=48201A RedLine=7A362C Hero=6A4220 Hero2=6A2E22 Thumb=6A5036 Glow=FFFFFF Halo=E0A04F
            """),
        New("snowfall", "برف‌بارش", "Snowfall", "بارش واقعی برف در شبِ زمستانی", "Real snowfall on a winter night", 1100, Scene.Snow, false, """
            Bg=08121C Bg2=12263A Side=0B1724 Side2=163049 Panel=101E2D Panel2=172A3E Panel3=20384F Line=2C4A66 Text=EEF7FF Muted=B3CBE0 Faint=94AFC8 Accent=CFE8FF Accent1=A8D4FF Accent2=8FB0F0 AccentSoft=24445F OnAccent=06141F Gold=FFC764 GoldSoft=3A2F17 Green=7DF0C2 GreenSoft=124A38 Red=FF8A9A RedSoft=45182A RedLine=73283A Hero=2A5078 Hero2=34407A Thumb=45617D Glow=FFFFFF Halo=A8D4FF
            """),
        New("embers", "اخگر", "Embers", "زغال گداخته و شعله‌های آرامِ آتش", "Warm glowing coals and gently flickering flames", 1200, Scene.Embers, false, """
            Bg=0F0706 Bg2=22100A Side=130A07 Side2=2B140B Panel=1A0E0B Panel2=251510 Panel3=331E17 Line=4A2A1F Text=FFEFE6 Muted=E3BFAE Faint=BE9686 Accent=FF6A2B Accent1=FF5A1F Accent2=FFB020 AccentSoft=55220E OnAccent=1A0600 Gold=FFD27A GoldSoft=45331A Green=7BE0A0 GreenSoft=153E2A Red=FF8A8A RedSoft=4D1D1D RedLine=7F3333 Hero=7A2208 Hero2=663C0A Thumb=61382A Glow=FFFFFF Halo=FF5A1F
            """),
        New("tilework", "کاشی‌کاری", "Tilework", "مقرنس و کاشی‌کاری اصیل ایرانی با نقش‌های لاجوردی و طلایی", "Authentic Persian muqarnas with lapis-blue and gold tilework", 1800, Scene.Tiles, false, """
            Bg=041A24 Bg2=082B3A Side=051E2A Side2=0A3446 Panel=092633 Panel2=0F3243 Panel3=164256 Line=205870 Text=EAF6F4 Muted=A9D0CE Faint=8CB6B6 Accent=E3BE62 Accent1=D9B04A Accent2=2BB5B0 AccentSoft=3F3A18 OnAccent=1A1203 Gold=FFD27A GoldSoft=45331A Green=7DF0C2 GreenSoft=124A38 Red=FF8A9A RedSoft=45182A RedLine=73283A Hero=0C4A5E Hero2=0F3F6A Thumb=2E6F85 Glow=FFFFFF Halo=2BB5B0
            """),
        New("inkwash", "آب‌ومرکب", "Ink wash", "جریان آرام مرکب آبی در آب", "Slowly swirling deep-blue ink in water", 1500, Scene.Ink, false, """
            Bg=181D31 Bg2=232D46 Side=151B2B Side2=222A40 Panel=252E43 Panel2=2F3950 Panel3=3B4560 Line=465571 Text=F0F4FF Muted=D2D9ED Faint=A8B5CE Accent=9FBDF8 Accent1=88ABEF Accent2=B8A5E8 AccentSoft=35466A OnAccent=151B2B Gold=FFD27A GoldSoft=45331A Green=7DE0B4 GreenSoft=143D32 Red=FF94A4 RedSoft=482035 RedLine=77364C Hero=34425E Hero2=403655 Thumb=45516D Glow=FFFFFF Halo=88ABEF
            """),
        New("prism", "منشور", "Prism", "شکست نور رنگی و طیف‌های درخشانِ پیوسته", "Continuously flowing prismatic light and spectral highlights", 2200, Scene.Prism, false, """
            Bg=0A0C12 Bg2=14162A Side=0D1017 Side2=191C33 Panel=12151F Panel2=1A1E2C Panel3=252A3C Line=343A52 Text=EFF2FA Muted=B4BCD4 Faint=96A0BC Accent=A78BFA Accent1=8B7CF6 Accent2=5EEAD4 AccentSoft=2C2658 OnAccent=0E0A24 Gold=FFC764 GoldSoft=3A2F17 Green=5EEAD4 GreenSoft=0F3A36 Red=FF8AA6 RedSoft=45182E RedLine=73283F Hero=3A2E7A Hero2=0F4F4D Thumb=474E6C Glow=FFFFFF Halo=8B7CF6
            """),
        New("mistmorn", "مه صبحگاهی", "Misty morning", "مه طلایی بر فراز دریاچه در صبح", "Golden morning mist drifting over a lake", 800, Scene.Mist, true, """
            Bg=E9EFEA Bg2=DCE7E0 Side=F6FAF7 Side2=E7F0EA Panel=FBFDFB Panel2=EAF1EC Panel3=D5E1D9 Line=C2D2C8 Text=17231D Muted=26382E Faint=62766A Accent=2F6F5C Accent1=3F7D6B Accent2=B8683F AccentSoft=D3EBE1 OnAccent=FFFFFF Gold=7A5200 GoldSoft=F6E7BE Green=0A6B45 GreenSoft=D5EFE1 Red=B0203A RedSoft=F8DCE1 RedLine=E5A5B0 Hero=CFE6DA Hero2=F1DCCB Thumb=A9BDB0 Glow=000000 Halo=3F7D6B
            """),
        New("meteors", "شهاب‌باران", "Meteor shower", "شهاب‌ها میان شاخه‌های درخت در آسمان پرستاره", "Shooting stars among silhouetted tree branches in a real night sky", 2000, Scene.Meteors, false, """
            Bg=101426 Bg2=19213A Side=0E1324 Side2=161D32 Panel=182036 Panel2=202A42 Panel3=2A344D Line=3C4762 Text=EEF2FF Muted=CFD7F1 Faint=A4B0CF Accent=FFE08A Accent1=FFD460 Accent2=9BAAFF AccentSoft=3F3825 OnAccent=101426 Gold=FFC764 GoldSoft=3A2F17 Green=6EE7B7 GreenSoft=0E3A2D Red=FF8A9A RedSoft=45182A RedLine=73283A Hero=313B69 Hero2=3F355F Thumb=4D5874 Glow=FFFFFF Halo=9BAAFF
            """),
        New("persepolis", "تخت جمشید", "Persepolis", "ستون‌های سنگیِ پلکان آپادانا زیر خورشید زرین و غبار", "Sandstone columns of the Apadana under a golden sun and drifting dust", 2400, Scene.Persepolis, false, """
            Bg=1B140D Bg2=3A2812 Side=17110B Side2=342411 Panel=322617 Panel2=3C3123 Panel3=463C2E Line=5B5145 Text=FFF4E0 Muted=B6AC9C Faint=988F81 Accent=E2B04A Accent1=D9A441 Accent2=3E8FB0 AccentSoft=503C1C OnAccent=0E0A06 Gold=FFC764 GoldSoft=3A2F17 Green=6EE7B7 GreenSoft=0E3A2D Red=FF8A9A RedSoft=45182A RedLine=73283A Hero=634B21 Hero2=28434B Thumb=5C5347 Glow=FFFFFF Halo=D9A441
            """),
        New("cyrus", "کوروش بزرگ", "Cyrus the Great", "آرامگاه کوروش در پاسارگاد، با کوه‌ها و آسمان ابری", "The real tomb of Cyrus at Pasargadae beneath a cloudy mountain sky", 2800, Scene.Cyrus, false, """
            Bg=151D26 Bg2=243241 Side=111A22 Side2=202B39 Panel=24303C Panel2=2F3C49 Panel3=394552 Line=4B5967 Text=FFF5E6 Muted=ECE3D3 Faint=BEB9B0 Accent=F0C75E Accent1=E3B64A Accent2=8ABEDC AccentSoft=4A3E2C OnAccent=111A22 Gold=FFC764 GoldSoft=3A2F17 Green=6EE7B7 GreenSoft=0E3A2D Red=FF8A9A RedSoft=45182A RedLine=73283A Hero=524432 Hero2=354B61 Thumb=52616C Glow=FFFFFF Halo=E3B64A
            """),
        New("christmas", "کریسمس", "Christmas", "گرمای شومینه و درخت کریسمس در حرکت", "A warm fireplace and moving Christmas tree lights", 1600, Scene.Christmas, false, """
            Bg=0A1A12 Bg2=12301E Side=08160F Side2=102C1C Panel=152D20 Panel2=21382B Panel3=2C4236 Line=44574D Text=FFF5F0 Muted=B1AFA9 Faint=91928C Accent=FF7070 Accent1=E5383B Accent2=2FA866 AccentSoft=47221D OnAccent=050D09 Gold=FFC764 GoldSoft=3A2F17 Green=6EE7B7 GreenSoft=0E3A2D Red=FF8A9A RedSoft=45182A RedLine=73283A Hero=5D2522 Hero2=185032 Thumb=45594E Glow=FFFFFF Halo=E5383B
            """),
        New("battlefield", "آخرالزمان", "Apocalypse", "خیابان متروکه، باران و مه در شهری آخرالزمانی", "An abandoned city street with rain, fog and wet reflections", 2200, Scene.Smoke, false, """
            Bg=0C141A Bg2=1C2931 Side=0B1116 Side2=19242A Panel=1B252B Panel2=26323A Panel3=303C44 Line=43525C Text=F1F4F2 Muted=D6DDE0 Faint=B3BEC4 Accent=FFC18A Accent1=F6A975 Accent2=85C7D1 AccentSoft=47362A OnAccent=0B151A Gold=FFC764 GoldSoft=3A2F17 Green=6EE7B7 GreenSoft=0E3A2D Red=FF8A9A RedSoft=45182A RedLine=73283A Hero=594234 Hero2=304D57 Thumb=47555A Glow=FFFFFF Halo=F6A975
            """),
        New("radiant", "رادیانت", "Radiant", "برش‌های تیز سرخ و فیروزه‌ای مثل تیراندازی‌های رقابتی", "Sharp red and teal slashes like a competitive shooter", 2000, Scene.Shards, false, """
            Bg=0B1016 Bg2=2A1018 Side=090E13 Side2=241018 Panel=23171E Panel2=2E2329 Panel3=392E34 Line=4F454B Text=F5F1F2 Muted=AAA9AC Faint=8C8C8F Accent=FF4D5A Accent1=FF4655 Accent2=3DE0C0 AccentSoft=3B171E OnAccent=06080B Gold=FFC764 GoldSoft=3A2F17 Green=6EE7B7 GreenSoft=0E3A2D Red=FF8A9A RedSoft=45182A RedLine=73283A Hero=68252E Hero2=1B534D Thumb=51474C Glow=FFFFFF Halo=FF4655
            """),
        New("blocky", "دنیای بلوکی", "Blocky world", "بلوک‌های پیکسلی سبز و خاکی که فرود می‌آیند", "Pixel blocks of grass and earth drifting down", 1500, Scene.Pixels, false, """
            Bg=12140F Bg2=2B2418 Side=0F110D Side2=262116 Panel=27241B Panel2=322F26 Panel3=3D3A32 Line=525049 Text=F0F5E8 Muted=A9ADA3 Faint=8C9086 Accent=6FD14F Accent1=5CBF3F Accent2=B07A3E AccentSoft=27441C OnAccent=090A08 Gold=FFC764 GoldSoft=3A2F17 Green=6EE7B7 GreenSoft=0E3A2D Red=FF8A9A RedSoft=45182A RedLine=73283A Hero=2E5521 Hero2=4E3B21 Thumb=54524B Glow=FFFFFF Halo=5CBF3F
            """),
        New("arcade", "آرکید", "Arcade", "ردیف مهاجمان فضایی که روی صفحه‌ی بنفش رژه می‌روند", "Rows of space invaders marching across a purple screen", 1800, Scene.Invaders, false, """
            Bg=0A0414 Bg2=2A0F4A Side=080311 Side2=240D3F Panel=231138 Panel2=2E1D42 Panel3=39294C Line=4F4160 Text=F7EEFF Muted=ABA3B4 Faint=8C8595 Accent=FF4FD8 Accent1=E83CC0 Accent2=38E8FF AccentSoft=481444 OnAccent=05020A Gold=FFC764 GoldSoft=3A2F17 Green=6EE7B7 GreenSoft=0E3A2D Red=FF8A9A RedSoft=45182A RedLine=73283A Hero=5E1955 Hero2=184E60 Thumb=514361 Glow=FFFFFF Halo=E83CC0
            """),
        New("synthwave", "سینت‌ویو", "Synthwave", "خورشیدِ راه‌راه و شبکه‌ی در حال حرکت به سمت افق", "A striped sun and a grid rushing toward the horizon", 2000, Scene.Synth, false, """
            Bg=12062A Bg2=3D0F56 Side=0F0524 Side2=340D4D Panel=301248 Panel2=3A1E51 Panel3=452A5A Line=59416D Text=FFF0FA Muted=B3A5B7 Faint=94879C Accent=FF6EC7 Accent1=FF4FA8 Accent2=FFB02E AccentSoft=541A4D OnAccent=090315 Gold=FFC764 GoldSoft=3A2F17 Green=6EE7B7 GreenSoft=0E3A2D Red=FF8A9A RedSoft=45182A RedLine=73283A Hero=6C225A Hero2=6C472C Thumb=5B446E Glow=FFFFFF Halo=FF4FA8
            """),
        New("sakura", "شکوفه‌ی گیلاس", "Cherry blossom", "شکوفه‌های صورتی گیلاس که با نسیم بهاری حرکت می‌کنند", "Real pink cherry blossoms swaying in a spring breeze", 1400, Scene.Petals, false, """
            Bg=1A1018 Bg2=3A1B2E Side=160E14 Side2=34192A Panel=321D2B Panel2=3C2836 Panel3=463440 Line=5B4A55 Text=FFF2F6 Muted=E9DAE4 Faint=C9B9C5 Accent=FFB7C9 Accent1=F59AB4 Accent2=C9A0E8 AccentSoft=573744 OnAccent=0D080C Gold=FFC764 GoldSoft=3A2F17 Green=6EE7B7 GreenSoft=0E3A2D Red=FF8A9A RedSoft=45182A RedLine=73283A Hero=6D4453 Hero2=5C4767 Thumb=5C4C57 Glow=FFFFFF Halo=F59AB4
            """),
        New("fireflies", "کرم شب‌تاب", "Fireflies", "جنگل سبز و خانهٔ متروکه میان کرم‌های شب‌تاب", "A green woodland and an overgrown house among glowing fireflies", 1300, Scene.Fireflies, false, """
            Bg=060D0A Bg2=0F2418 Side=050B08 Side2=0D1F15 Panel=122119 Panel2=1E2C24 Panel3=2A3730 Line=414D47 Text=EAF5E4 Muted=A1AB9E Faint=838D82 Accent=D9F25E Accent1=C6E04A Accent2=4FD08A AccentSoft=3C481C OnAccent=030605 Gold=FFC764 GoldSoft=3A2F17 Green=6EE7B7 GreenSoft=0E3A2D Red=FF8A9A RedSoft=45182A RedLine=73283A Hero=44511E Hero2=22573B Thumb=444F49 Glow=FFFFFF Halo=C6E04A
            """),
        New("deep", "اعماق", "The deep", "حباب‌ها، پرتوهای نور و ماهی‌های سایه‌وار در آبی عمیق", "Bubbles, light rays and shadowy fish in deep blue", 1700, Scene.Deep, false, """
            Bg=02101B Bg2=04304A Side=020E17 Side2=042A41 Panel=0B293B Panel2=173445 Panel3=233E4F Line=3C5462 Text=E6F8FF Muted=9DAEB6 Faint=7F9098 Accent=4FD1E8 Accent1=2BB8D8 Accent2=3D7BFF AccentSoft=0D3F50 OnAccent=01080E Gold=FFC764 GoldSoft=3A2F17 Green=6EE7B7 GreenSoft=0E3A2D Red=FF8A9A RedSoft=45182A RedLine=73283A Hero=125063 Hero2=183972 Thumb=3D5564 Glow=FFFFFF Halo=2BB8D8
            """),
        New("storm", "طوفان", "Storm", "باران شدید و مه در جنگل", "A real forest downpour through mist", 1900, Scene.Storm, false, """
            Bg=0B0E15 Bg2=1B2133 Side=090C12 Side2=181D2D Panel=1B1F2D Panel2=262A38 Panel3=323542 Line=494C57 Text=EEF1FA Muted=A5A8B1 Faint=888B93 Accent=B7C7FF Accent1=9DB2FF Accent2=F5E27A AccentSoft=343C57 OnAccent=06070A Gold=FFC764 GoldSoft=3A2F17 Green=6EE7B7 GreenSoft=0E3A2D Red=FF8A9A RedSoft=45182A RedLine=73283A Hero=424C6E Hero2=48452F Thumb=4B4D59 Glow=FFFFFF Halo=9DB2FF
            """),
        New("tropicalstorm", "طوفان گرمسیری", "Tropical Storm", "باران موسمی و نخل‌هایی که در باد شدید می‌رقصند", "Real monsoon rain and palms swaying in strong wind", 1900, Scene.TropicalStorm, false, """
            Bg=081611 Bg2=142B22 Side=0A1C15 Side2=19372A Panel=142820 Panel2=203A2E Panel3=30483B Line=425F51 Text=F4FFF8 Muted=C9DDD2 Faint=96B3A3 Accent=8CE6BA Accent1=6CCCA8 Accent2=8BAED0 AccentSoft=254E3D OnAccent=04120C Gold=FFD078 GoldSoft=3A2F17 Green=7DF0C2 GreenSoft=124A38 Red=FF9A9A RedSoft=45182A RedLine=73283A Hero=24463B Hero2=33463A Thumb=496756 Glow=FFFFFF Halo=6CCCA8
            """),
        New("galaxy", "کهکشان", "Galaxy", "نمای واقعی راه شیری در آسمان شب", "Real Milky Way time-lapse over a lake", 2600, Scene.Galaxy, false, """
            Bg=07040F Bg2=241049 Side=06030D Side2=1E0E3D Panel=1E1235 Panel2=291E3F Panel3=342A49 Line=4B415D Text=F3EEFF Muted=A7A3B2 Faint=898593 Accent=C9A0FF Accent1=A97BFF Accent2=FF7AD0 AccentSoft=342552 OnAccent=040208 Gold=FFC764 GoldSoft=3A2F17 Green=6EE7B7 GreenSoft=0E3A2D Red=FF8A9A RedSoft=45182A RedLine=73283A Hero=45316A Hero2=653158 Thumb=4C445F Glow=FFFFFF Halo=A97BFF
            """),
        New("orbit", "ایستگاه فضایی", "Space station", "نمای واقعی ایستگاه فضایی بر فراز زمین", "A real view of the space station above Earth", 2000, Scene.Orbit, false, """
            Bg=070B10 Bg2=12202E Side=06090E Side2=101C28 Panel=141E27 Panel2=202932 Panel3=2C343D Line=434B52 Text=ECF4FA Muted=CFDCE8 Faint=A8BBCB Accent=7FE3FF Accent1=52D0F5 Accent2=8FA8FF AccentSoft=1C4250 OnAccent=040608 Gold=FFC764 GoldSoft=3A2F17 Green=6EE7B7 GreenSoft=0E3A2D Red=FF8A9A RedSoft=45182A RedLine=73283A Hero=245667 Hero2=3B476B Thumb=454C54 Glow=FFFFFF Halo=52D0F5
            """),
        New("teahouse", "کلبه جنگلی", "Forest Cabin", "کلبهٔ چوبی کنار آب با دود واقعی دودکش", "A quiet wooden cabin by the water with real chimney smoke", 1300, Scene.Steam, false, """
            Bg=101813 Bg2=20372B Side=0E1711 Side2=1B3024 Panel=20362A Panel2=2D4236 Panel3=374D40 Line=4A6053 Text=F2F7EF Muted=CFDDCF Faint=ABBDAE Accent=9DD6AD Accent1=8DC99D Accent2=E6B778 AccentSoft=355B43 OnAccent=101C14 Gold=FFC764 GoldSoft=3A2F17 Green=6EE7B7 GreenSoft=0E3A2D Red=FF8A9A RedSoft=45182A RedLine=73283A Hero=34503E Hero2=50402B Thumb=4E6857 Glow=FFFFFF Halo=8DC99D
            """),
        New("yalda", "شب یلدا", "Yalda night", "سفرهٔ شب یلدا با انار، هندوانه، چای و فانوس", "A Persian Yalda table with pomegranate, watermelon, tea and lanterns", 1700, Scene.Yalda, false, """
            Bg=14060B Bg2=3A0D1A Side=110509 Side2=320C17 Panel=2F111A Panel2=391D25 Panel3=442931 Line=594148 Text=FFEFEA Muted=B4A4A3 Faint=958686 Accent=FF4D6A Accent1=E8284A Accent2=FFB347 AccentSoft=4F101D OnAccent=0A0306 Gold=FFC764 GoldSoft=3A2F17 Green=6EE7B7 GreenSoft=0E3A2D Red=FF8A9A RedSoft=45182A RedLine=73283A Hero=651323 Hero2=6D4822 Thumb=5A434A Glow=FFFFFF Halo=E8284A
            """),
        New("koi", "حوض ماهی قرمز", "Koi pond", "موج‌های حوض و ماهی‌های قرمز و زرین", "Pond ripples and red-gold fish", 1900, Scene.Ripples, false, """
            Bg=04141A Bg2=0B3A44 Side=031116 Side2=0A323C Panel=0F2F37 Panel2=1B3941 Panel3=27444B Line=3F595F Text=EAF7F5 Muted=A0AEAF Faint=829192 Accent=FF7A45 Accent1=FF6A33 Accent2=FFD27A AccentSoft=4A2C21 OnAccent=020A0D Gold=FFC764 GoldSoft=3A2F17 Green=6EE7B7 GreenSoft=0E3A2D Red=FF8A9A RedSoft=45182A RedLine=73283A Hero=633524 Hero2=454533 Thumb=415A61 Glow=FFFFFF Halo=FF6A33
            """),
        New("matrix", "ماتریکس", "Matrix", "رقم‌های سبز در حاشیهٔ یک زمینهٔ تیره", "Green digits falling at the edges of a dark scene", 1500, Scene.Matrix, false, """
            Bg=000A04 Bg2=02240F Side=000803 Side2=021F0D Panel=091F11 Panel2=152A1D Panel3=223529 Line=3A4C41 Text=E4FFEC Muted=9BB1A2 Faint=7D9184 Accent=3DFF7A Accent1=22E866 Accent2=00B85A AccentSoft=0A481F OnAccent=000502 Gold=FFC764 GoldSoft=3A2F17 Green=6EE7B7 GreenSoft=0E3A2D Red=FF8A9A RedSoft=45182A RedLine=73283A Hero=0D5E29 Hero2=004C25 Thumb=3D4D43 Glow=FFFFFF Halo=22E866
            """),
        New("bauhaus", "باهاوس", "Bauhaus", "شکل‌های هندسیِ رنگیِ شناور روی کاغذِ روشن", "Floating primary-colour shapes on pale paper", 1400, Scene.Shapes, true, """
            Bg=F4EFE6 Bg2=E9E2D3 Side=FBF8F1 Side2=F0E9DA Panel=FFFFFF Panel2=F1ECE0 Panel3=E0D8C6 Line=D2C9B4 Text=171717 Muted=4A4640 Faint=6B665E Accent=B52418 Accent1=D93A2B Accent2=2A56C6 AccentSoft=FBEDEA OnAccent=FFFFFF Gold=7A5200 GoldSoft=F6E7BE Green=0A6B45 GreenSoft=D5EFE1 Red=B0203A RedSoft=F8DCE1 RedLine=E5A5B0 Hero=F3D9A8 Hero2=C9D8F5 Thumb=BDB39D Glow=000000 Halo=2A56C6
            """),
    ];

    public static bool IsAvailable(string? key) => All.Any(t => t.Key == key);
    public static PremiumTheme? Find(string? key) => All.FirstOrDefault(t => t.Key == key);
}

public static class PremiumThemes
{
    public static Palette? FindPalette(string? key) => PremiumTheme.Find(key)?.Palette;
}
