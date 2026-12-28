// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;

namespace LibreWinForms.Platform;

/// <summary>The texts of the color and the font dialog, in the languages of the message box, and in English for the others.</summary>
internal sealed record DialogTexts(
    string Color,
    string BasicColors,
    string CustomColors,
    string HtmlColor,
    string AddColor,
    string DefineColors,
    string Font,
    string FontStyle,
    string Size,
    string Underline,
    string Strikeout,
    string Apply,
    string Regular,
    string Bold,
    string Italic,
    string BoldItalic,
    string NoPreview)
{
    private static readonly DialogTexts s_english = new("Color", "Basic colors", "Custom colors", "HTML color", "Add Custom", "Define Custom",
        "Font", "Font style", "Size", "Underline", "Strikeout", "Apply", "Regular", "Bold", "Italic", "Bold Italic", "Preview unavailable");

    private static readonly Dictionary<string, DialogTexts> s_texts = new(StringComparer.OrdinalIgnoreCase)
    {
        ["en"] = s_english,
        ["cs"] = new("Barva", "Základní barvy", "Vlastní barvy", "Barva HTML", "Přidat barvu", "Definovat barvy",
            "Písmo", "Řez písma", "Velikost", "Podtržené", "Přeškrtnuté", "Použít", "Obyčejné", "Tučné", "Kurzíva", "Tučná kurzíva", "Náhled není k dispozici"),
        ["de"] = new("Farbe", "Grundfarben", "Benutzerdefinierte Farben", "HTML-Farbe", "Farbe hinzufügen", "Farben definieren",
            "Schriftart", "Schriftschnitt", "Schriftgrad", "Unterstrichen", "Durchgestrichen", "Übernehmen", "Standard", "Fett", "Kursiv", "Fett Kursiv", "Keine Vorschau verfügbar"),
        ["es"] = new("Color", "Colores básicos", "Colores personalizados", "Color HTML", "Agregar color", "Definir colores",
            "Fuente", "Estilo de fuente", "Tamaño", "Subrayado", "Tachado", "Aplicar", "Normal", "Negrita", "Cursiva", "Negrita cursiva", "Vista previa no disponible"),
        ["fi"] = new("Väri", "Perusvärit", "Mukautetut värit", "HTML-väri", "Lisää väri", "Määritä värejä",
            "Fontti", "Fonttityyli", "Koko", "Alleviivaus", "Yliviivaus", "Käytä", "Normaali", "Lihavoitu", "Kursivoitu", "Lihavoitu kursivoitu", "Esikatselu ei ole käytettävissä"),
        ["fr"] = new("Couleur", "Couleurs de base", "Couleurs personnalisées", "Couleur HTML", "Ajouter la couleur", "Définir les couleurs",
            "Police", "Style", "Taille", "Souligné", "Barré", "Appliquer", "Normal", "Gras", "Italique", "Gras italique", "Aperçu non disponible"),
        ["hu"] = new("Szín", "Alapszínek", "Egyéni színek", "HTML-szín", "Szín hozzáadása", "Színek megadása",
            "Betűtípus", "Betűstílus", "Méret", "Aláhúzott", "Áthúzott", "Alkalmaz", "Normál", "Félkövér", "Dőlt", "Félkövér dőlt", "Az előnézet nem érhető el"),
        ["it"] = new("Colore", "Colori di base", "Colori personalizzati", "Colore HTML", "Aggiungi colore", "Definisci colori",
            "Tipo di carattere", "Stile", "Dimensione", "Sottolineato", "Barrato", "Applica", "Normale", "Grassetto", "Corsivo", "Grassetto corsivo", "Anteprima non disponibile"),
        ["ja"] = new("色", "基本色", "作成した色", "HTML カラー", "色の追加", "色の作成",
            "フォント", "スタイル", "サイズ", "下線", "取り消し線", "適用", "標準", "太字", "斜体", "太字 斜体", "プレビューを表示できません"),
        ["ko"] = new("색", "기본 색", "사용자 지정 색", "HTML 색", "색 추가", "색 정의",
            "글꼴", "글꼴 스타일", "크기", "밑줄", "취소선", "적용", "보통", "굵게", "기울임꼴", "굵은 기울임꼴", "미리 보기를 사용할 수 없음"),
        ["nl"] = new("Kleur", "Basiskleuren", "Aangepaste kleuren", "HTML-kleur", "Kleur toevoegen", "Kleuren definiëren",
            "Lettertype", "Tekenstijl", "Grootte", "Onderstrepen", "Doorhalen", "Toepassen", "Standaard", "Vet", "Cursief", "Vet cursief", "Voorbeeld niet beschikbaar"),
        ["no"] = new("Farge", "Grunnleggende farger", "Egendefinerte farger", "HTML-farge", "Legg til farge", "Definer farger",
            "Skrift", "Skriftstil", "Størrelse", "Understreking", "Gjennomstreking", "Bruk", "Vanlig", "Fet", "Kursiv", "Fet kursiv", "Forhåndsvisning er ikke tilgjengelig"),
        ["pl"] = new("Kolor", "Kolory podstawowe", "Kolory niestandardowe", "Kolor HTML", "Dodaj kolor", "Definiuj kolory",
            "Czcionka", "Styl czcionki", "Rozmiar", "Podkreślenie", "Przekreślenie", "Zastosuj", "Normalny", "Pogrubiony", "Kursywa", "Pogrubiona kursywa", "Podgląd niedostępny"),
        ["pt"] = new("Cor", "Cores básicas", "Cores personalizadas", "Cor HTML", "Adicionar cor", "Definir cores",
            "Tipo de letra", "Estilo do tipo de letra", "Tamanho", "Sublinhado", "Rasurado", "Aplicar", "Normal", "Negrito", "Itálico", "Negrito itálico", "Pré-visualização indisponível"),
        ["pt-BR"] = new("Cor", "Cores básicas", "Cores personalizadas", "Cor HTML", "Adicionar cor", "Definir cores",
            "Fonte", "Estilo da fonte", "Tamanho", "Sublinhado", "Riscado", "Aplicar", "Normal", "Negrito", "Itálico", "Negrito itálico", "Visualização indisponível"),
        ["ro"] = new("Culoare", "Culori de bază", "Culori particularizate", "Culoare HTML", "Adăugare culoare", "Definire culori",
            "Font", "Stil font", "Dimensiune", "Subliniere", "Tăiere text", "Aplicare", "Obișnuit", "Aldin", "Cursiv", "Cursiv aldin", "Examinarea nu este disponibilă"),
        ["ru"] = new("Цвет", "Основные цвета", "Дополнительные цвета", "Цвет HTML", "Добавить цвет", "Определить цвет",
            "Шрифт", "Начертание", "Размер", "Подчёркнутый", "Зачёркнутый", "Применить", "Обычный", "Полужирный", "Курсив", "Полужирный курсив", "Просмотр недоступен"),
        ["sv"] = new("Färg", "Grundläggande färger", "Anpassade färger", "HTML-färg", "Lägg till färg", "Definiera färger",
            "Teckensnitt", "Teckenstil", "Storlek", "Understruken", "Genomstruken", "Verkställ", "Normal", "Fet", "Kursiv", "Fet kursiv", "Förhandsgranskning är inte tillgänglig"),
        ["tr"] = new("Renk", "Temel renkler", "Özel renkler", "HTML rengi", "Renk ekle", "Renk tanımla",
            "Yazı tipi", "Yazı tipi stili", "Boyut", "Altı çizili", "Üstü çizili", "Uygula", "Normal", "Kalın", "İtalik", "Kalın italik", "Önizleme kullanılamıyor"),
        ["zh-Hans"] = new("颜色", "基本颜色", "自定义颜色", "HTML 颜色", "添加颜色", "定义颜色",
            "字体", "字形", "大小", "下划线", "删除线", "应用", "常规", "粗体", "斜体", "粗斜体", "无法预览"),
        ["zh-Hant"] = new("色彩", "基本色彩", "自訂色彩", "HTML 色彩", "新增色彩", "定義色彩",
            "字型", "字型樣式", "大小", "底線", "刪除線", "套用", "標準", "粗體", "斜體", "粗斜體", "無法預覽"),
    };

    internal static DialogTexts ForCulture(CultureInfo culture)
    {
        for (CultureInfo current = culture; current.Name.Length != 0; current = current.Parent)
        {
            // Norwegian is "nb" or "nn" on a system, and .NET has "no" as their parent only on Windows.
            string name = current.Name is "nb" or "nn" ? "no" : current.Name;
            if (s_texts.TryGetValue(name, out DialogTexts? texts)) return texts;
        }

        return s_english;
    }
}
