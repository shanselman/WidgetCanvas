using System.Globalization;
using System.Text.Json;

namespace WidgetCore;

public sealed record AppTheme(string? Palette = null, bool? Dark = null, bool HighContrast = false, string? Vision = null)
{
    public static AppTheme Read(IEnumerable<(string Name, string Value)> settings)
    {
        var saved = settings.DistinctBy(s => s.Name).ToDictionary(s => s.Name[(s.Name.LastIndexOf('.') + 1)..], s => s.Value);
        string? Text(string name)
        {
            try { return saved.TryGetValue(name, out var value) ? JsonSerializer.Deserialize<string>(value) : null; }
            catch (JsonException) { return null; }
        }
        return new(Text("name"), Text("mode") switch { "dark" => true, "light" => false, _ => null }, saved.GetValueOrDefault("highContrast") == "true", Text("colorVisionProfile"));
    }
}

public static class CopilotPalette
{
    public const string Usual = "GitHub";
    // Mixing amber with white would make it fade.
    private const uint White = 0xFFFFFFFF, Black = 0xFF000000, Yellow = 0xFFFFEE80;

    // Surface, text, red, amber, green, blue and purple, in light and then dark. Palettes without a distinct amber use GitHub's.
    // See THIRD-PARTY-NOTICES.txt.
    private static readonly Dictionary<string, uint[][]> palettes = Parse("""
        GitHub|F2F2F2 202329 CF222E 9A6700 116329 0969DA 8250DF|1B1F25 EFF6FC FF7B72 D29922 3FB950 58A6FF BC8CFF
        GitHub Dimmed|F2F2F2 202329 CF222E 9A6700 116329 0969DA 8250DF|2C323B D2D6E1 F47067 C69026 57AB5A 539BF5 B083F0
        Fox|EBE6E5 3C2A59 A5222F AC5402 396847 2848A9 6E33CE|242D3A CDCED0 C94F6D DBC074 81B29A 719CD6 9D79D6
        IC Orange PPL|EBE5DD 3F290E 882000 785800 585000 783000 B83000|33302C FFCC84 C13900 CAAF00 A4A900 BD6D00 FC5E00
        Monochrome|E3E8ED 0F162B 0F172A 9A6700 69707D 979CA6 0F172A|1D2436 F1F6F8 F1F5F9 D29922 979CA6 69707D F1F5F9
        Noctis Azureus|EFEEE4 005560 E34E1C F49725 00B368 0094F0 FF5792|123145 BED0DB E66533 E4B781 49E9A6 49ACE9 DF769B
        Notionish|F1F1F1 1A1A18 E32D14 E89D01 14832B 0075DE 7237AE|262625 F5F5F4 F77463 FFC95E 68CE7E 62AEF0 AD6DED
        Polychrome|F1EEF5 502CB4 F42A2A A97E50 6B3DF1 502DB4 A97E50|33303D BCB4D9 FF6347 FFE685 A59CCC BBB4D8 FFE685
        Selene Selenized|F2E9D2 394D51 D4212B B38800 539100 0073D2 CB4C99|114651 C7D7D7 FD564E E3B230 80B83C 0096F5 F176BD
        Tokyo Night|D7DAE5 3861BF F52A65 8C6C3E 587539 2E7DE9 9854F1|242532 C0C9F4 F7768E E0AF68 9ECE6A 7AA2F7 BB9AF7
        Xotopio|EAE8E7 212221 DE3D3B C9BD62 3F987F 5885A5 D6438A|131524 FFFFFF F90086 FFF900 44B6FC 54D4FF F90086
        A cup of coffee|ECECEC 000000 CD3131 949800 00BC00 0451A5 BC05BC|282828 BEBEBE CD3131 E5E510 0DBC79 2472C8 BC3FBC
        ABOLKOG|F2F2F2 23292E BF616A EBCB8B A3BE8C 81A1C1 B48EAD|33373F D9DDE8 BF616A EBCB8B A3BE8C 81A1C1 B48EAD
        Aurora|F2E9D1 493300 B80038 8A6000 3A7A20 2040C8 B82C1C|30302E FFC928 F0266F D29922 8FD46D 4F6EF7 EE5D43
        Ayu|EFF0F1 5B6265 F07171 EBA400 86B300 22A4E6 A37ACC|292E39 CDCAC2 F06B5C E6B752 BFE76D 3BBBF4 D09FFD
        Base16 Flat|E5EAEB 7F8C8D E74C3C E67E22 2ECC71 3498DB 9B59B6|374859 E0E1DF E74C3C E67E22 2ECC71 3498DB 9B59B6
        Base16 Mocha|ECE5E1 635140 CB6077 D28B71 BEB55B 8AB3B5 A89BB9|443B31 D0C9C5 CB6077 D28B71 BEB55B 8AB3B5 A89BB9
        Blue Dolphin|DDE8EB 0E343F B82838 7A5800 1A6828 1A58A0 6028A0|0C718B C5F2FF FF8288 F4D69F B4E88D AAC8FF D8A8FF
        Calm Days, Sober Nights Sky|F6F6F8 687081 EB6C81 EDC045 00B342 2EA0D1 B375C7|242B3B D3DAE7 ED7480 F2D988 70CC92 6ED0FA EAB9FA
        Catppuccin Frappé|E5E7ED 4C4E69 D20F39 DF8E1D 40A02B 1E66F5 EA76CB|393D50 C7D1F4 E78284 E5C890 A6D189 8CAAEE F4B8E4
        Catppuccin Macchiato|E5E7ED 4C4E69 D20F39 DF8E1D 40A02B 1E66F5 EA76CB|2E3145 CAD2F4 ED8796 EED49F A6DA95 8AADF4 F5BDE6
        Catppuccin Mocha|E5E7ED 4C4E69 D20F39 DF8E1D 40A02B 1E66F5 EA76CB|28293A CCD5F3 F38BA8 F9E2AF A6E3A1 89B4FA F5C2E7
        Chai|ECECEC 383A43 D52652 DF621B 239749 275FE4 823EF0|0C0D14 BECFDA E66533 E4B781 49E9A6 49ACE9 DF769B
        Chinolor|ECE8E1 2A322B EE3F4D 7A6200 96C24E 619AC3 D276A3|363B36 E5DFD7 EE3F4D F9D367 96C24E 619AC3 D276A3
        Cyberdyne|DFE1E7 0B3825 B83018 786000 006838 0048A0 8050B0|141F49 01FE91 FF8373 D2A700 00C172 0071CF FF90FE
        Desert|EAE4DF 59310D B80000 6A5800 006830 6A3C18 886020|3F3F3F FEFEFE FF2B2B F0E68C 98FB98 CD853F FFDEAD
        Django Reborn Again|DFE9E4 133728 B84000 7A6800 1A5818 1A3820 484848|122A20 DBDEDC FD6209 FFE862 5DBA5A 3D7A60 F8F8F8
        Espresso|E3E3DD 1A3D3C 9E5A5A 8B7355 6B7D5E 4A6670 7A6B7A|29211D D5C5B1 E88878 D29922 A4C484 88B4D4 C4A4DD
        EyeHealth|F8F1DF 8D634B DA4453 FF9800 37BC9B 4A89DC D770AD|4D4D4D FFFFFF DA4453 FF9800 37BC9B 4A89DC D770AD
        Flexoki|F1EEE3 0F0F0E AF3029 AD8301 66800B 205EA6 A02F6F|1B1A1A CFCEC3 D14D41 D0A215 879A39 4385BE CE5D97
        Garbage Oracle|ECD4E8 880057 A4303F 9A6700 376954 684F54 7B3E19|42293D F1E2F1 FB9495 D29922 C1EDCC 19D3DB AAFDB0
        Gruvbox Material|F2E7BE 664835 C14A4A B47109 6C782E 45707A 945E80|33312F D4BF97 EA6962 D29922 A9B665 7DAEA3 D3869B
        Homebrew|DDEBDD 0E3F0E 7A0000 585800 005800 080878 780078|000F00 00FE00 990000 999900 00A600 4D72FF B200B2
        IKKI|F8F3EA 8D624B DA4453 FF9800 37BC9B 4A89DC D770AD|5B5B5B D6D6D6 DA4453 FF9800 37BC9B 4A89DC D770AD
        Kanso Ink|E6E5E3 21262D C84053 77713F 6F894E 4D699B B35B79|1F2227 C5C8C8 C4746E D29922 8A9A7B 8BA4B0 A292A3
        Kary Pro Colors|E5EEF7 3678B6 C94824 A56416 428226 3778B7 B052A1|252525 CBCBCB D38569 BC9550 7DA76F 819DC2 B98EB2
        Light purple|E5DFE1 4F3063 DE3D3B E0AF02 08916A 288ED7 D6438A|453445 FEE3E4 E05470 EBB984 A4BC77 8078D1 EB579C
        Mondrian|F0F0F0 010101 DB4437 F4B400 0F9D58 4285F4 DB4437|28283B FFFFFF EA4335 FBBC04 34A853 4285F4 9C27B0
        Monochrome Stone|E8E8E7 1C1918 1C1917 9A6700 73716F 9E9D9C 1C1917|292624 F5F5F3 F5F5F4 D29922 9E9D9C 73716F F5F5F4
        Monokai Pro Spectrum|ECE3DC 2D242D CE4770 B16803 218871 D4572B 6851A2|2F2E2F F8F0FE FC618D FCE566 7BD88F FD9353 948AE3
        Monospace|F2F2F3 20293A D03941 A65921 007B49 3C60DD 6F4CDE|232B36 D9DEE8 F76769 FFA23E 17B877 708FFF A87FFB
        Noctis Hibernus|E5ECED 015661 E34E1C F49725 00B368 0094F0 FF5792|322F49 C6C3D7 E66533 E4B781 49E9A6 49ACE9 DF769B
        Noir Essence|E8E4DC 010000 D15F59 7A6E00 A9B665 699289 C47D90|1F2021 F8F2EA EA6962 E78A4E 89B482 7DAEA3 D3869B
        Nord Midnight|E1E4E9 2F3540 BF616A B8941E 6B8B4F 3B5E85 8B5E84|25292F D9DFE8 BF616A EBCB8B A3BE8C 81A1C1 B48EAD
        Phonebook|DBCDBA 4A341B F54E42 D69A00 2F9369 1E88E5 6547B8|373026 E6C66E F54E42 D29922 27A06C 1E88E5 6547B8
        Purplepeter|E3DFEC 1F103A B04848 806848 487040 0D7D94 883878|362655 ECE8FB FF796D EFDFAC 99B481 66D9EF E78FCD
        Rainglow Codecourse|F5F7F8 547E92 BA0E2E 9A6700 1EA8FC 547F91 1EA8FC|101416 B6CDD8 BA0E2E D29922 1EA8FC FFFFFF 1EA8FC
        Rainglow Crisp|F2F1F2 231A23 BA0E2E 9A6700 99769B FC6A0F FC6A0F|1B181B FFFFFF BA0E2E D29922 CBA0CD FC6A0F FC6A0F
        Rainglow Lavender|F2F2F2 29232E BA0E2E 9A6700 A29DFA F5B0EF 8E6DA6|151317 E1CFEE BA0E2E D29922 A29DFA F5B0EF 8E6DA6
        Remedy Tilted|F4EDDE 553E0F A54242 DE935F 8C9440 5F819D 85678F|4A3E3B F6DFB4 A54242 DE935F 8C9440 5F819D 85678F
        Rosé Pine|F0EAE6 575178 B4637A EA9D34 286983 56949F 907AA9|252330 E1DFF5 EB6F92 F6C177 31748F 9CCFD8 C4A7E7
        Shades of Purple|EFEEF6 362F6A 8C1F2B 665000 176000 462C9F 7E1E5A|3A385F FFFEFF FF7B72 FAD000 3AD900 A599E9 FB94FF
        Soft Color|EFF5EA 5B5959 CD3131 949800 00BC00 0451A5 BC05BC|313231 E7FEF3 CD3131 E5E510 0DBC79 2472C8 BC3FBC
        Tearout|DAE1D5 262823 905048 9A6700 505038 705038 785038|404235 F3D3AE CC967B D29922 97976D B5955E C9A554
        Tomorrow Night Eighties|F4F4F4 4E4E4B C82829 EAB700 718C00 4271AE 8959A8|373737 CDCDCD F2777A FFCC66 99CC99 6699CC CC99CC
        Vaporizer Turquoise|E6E9E6 1A4817 CD3131 949800 00BC64 5F9FE6 BC05BC|212320 9CC794 CD3131 949800 00BC64 5F9FE6 BC05BC
        Yuttari|F4E2E9 4B3C43 B85E5E C2A875 7A9B7A 7A8BB8 A67BA6|2B2529 FFEEF5 C06868 CCB07E 82A682 8494C0 B085B0
        Zenbones Rosebones|F3EBE6 724242 B5637A EC9D33 286A84 5795A0 917BA9|26232F E2D5D3 EB7193 F6C074 317490 9CCFD8 C4A7E7
        Zhxo'red|F7EEEA 76788F C43D3D CF9E0D 00BC6D 1F5FA5 A313D7|232326 ACACAC E03C3C EEC051 22CD8B 668BE2 A34BB0
        """);

    // Open, closed and merged, in light and then dark.
    private static readonly Dictionary<string, uint[][]> filters = Parse("""
        protanopia|002C42 4F1500 5E5E5E|EBFFFE FAD3BD EDFFAD
        deuteranopia|021C27 825500 5E5E5E|EBFDFF F3FFAD DDDDC6
        tritanopia|156900 B80A27 5E5E5E|1FFF35 FBD0D7 C2FFB8
        """);

    public static string[] Names { get; } = [.. palettes.Keys];

    private static Dictionary<string, uint[][]> Parse(string table) => table.Split('\n').Select(line => line.Trim().Split('|')).ToDictionary(p => p[0],
        p => p[1..].Select(mode => mode.Split(' ').Select(c => 0xFF000000 | uint.Parse(c, NumberStyles.HexNumber)).ToArray()).ToArray());

    public static IReadOnlyDictionary<string, uint> Colors(string? name, bool dark, AppTheme app, IReadOnlyDictionary<string, uint> usual)
    {
        var filter = filters.GetValueOrDefault(app.Vision ?? "");
        var palette = palettes.GetValueOrDefault(name ?? Usual) ?? palettes[Usual];
        int mode = dark ? 1 : 0;
        if (palette[mode].SequenceEqual(palettes[Usual][mode]) && filter == null && !app.HighContrast) return usual;

        var (surface, text, red, amber, green, blue, purple) = palette[mode] is [var a, var b, var c, var d, var e, var f, var g] ? (a, b, c, d, e, f, g) : default;
        if (filter?[mode] is [var open, var closed, var merged]) (green, red, purple) = (open, closed, merged);
        double words = app.HighContrast ? 7 : 4.5, marks = app.HighContrast ? 4.5 : 3, line = app.HighContrast ? 0.5 : 0;
        uint far = dark ? White : Black;
        if (dark) surface = Until(surface, Black, White, app.HighContrast ? 11 : 7);
        // Contrast is lowest on the hovered row.
        uint pointed = Mix(surface, text, 0.07);
        uint Readable(uint color, double ratio) => Until(color, far, pointed, ratio);
        text = Readable(text, words);
        uint Shade(double light, double night) => Mix(surface, text, dark ? night : light);
        uint accent = Readable(blue, words);
        var colors = new Dictionary<string, uint>
        {
            ["SurfaceBrush"] = surface, ["CardBrush"] = dark ? Shade(0, 0.05) : Mix(surface, White, 0.6), ["EdgeBrush"] = Shade(Math.Max(line, 0.12), Math.Max(line, 0.16)),
            ["TrackBrush"] = Shade(Math.Max(line, 0.12), Math.Max(line, 0.2)), ["TagBrush"] = Shade(Math.Max(line, 0.22), Math.Max(line, 0.26)),
            ["ButtonBackground"] = Shade(0.05, 0.13), ["ButtonBackgroundPointerOver"] = Shade(0.12, 0.2), ["ButtonBackgroundPressed"] = Shade(0.18, 0.1),
            ["AccentButtonBackground"] = accent, ["AccentButtonBackgroundPointerOver"] = Mix(accent, far, 0.15), ["AccentButtonBackgroundPressed"] = Mix(accent, far, 0.3),
            ["SubtleButtonBackgroundPointerOver"] = pointed, ["SubtleButtonBackgroundPressed"] = Shade(0.12, 0.12),
            ["TextBrush"] = text, ["QuietBrush"] = Readable(Shade(0.7, 0.7), words), ["InkBrush"] = Readable(Shade(0.86, 0.82), marks),
            ["ChatBrush"] = Readable(Shade(0.66, 0.66), marks), ["RestBrush"] = Shade(0.18, 0.26),
            ["MergedBrush"] = Readable(purple, marks), ["OpenBrush"] = Readable(green, marks), ["ClosedBrush"] = Readable(red, marks),
            ["AttentionBrush"] = Until(amber, dark ? Yellow : Black, pointed, words), ["UnreadBrush"] = accent
        };
        foreach (var (key, color) in usual) colors.TryAdd(key, Readable(color, marks));
        return colors;
    }

    public static double Contrast(uint first, uint second)
    {
        double a = Light(first), b = Light(second);
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }

    private static double Light(uint color)
    {
        double Part(int shift) => ((color >> shift) & 255) / 255d is var v && v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        return 0.2126 * Part(16) + 0.7152 * Part(8) + 0.0722 * Part(0);
    }

    private static uint Mix(uint from, uint to, double amount)
    {
        uint Part(int shift) => (uint)Math.Round(((from >> shift) & 255) * (1 - amount) + ((to >> shift) & 255) * amount) << shift;
        return Black | Part(16) | Part(8) | Part(0);
    }

    private static uint Until(uint color, uint toward, uint under, double ratio)
    {
        uint moved = color;
        for (double amount = 0.04; Contrast(moved, under) < ratio && amount <= 1; amount += 0.04) moved = Mix(color, toward, amount);
        return moved;
    }
}
