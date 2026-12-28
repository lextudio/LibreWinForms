// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#pragma warning disable IDE0005 // This file is also compiled by projects without implicit usings.
using System;
using System.Collections.Generic;
using System.Globalization;
#pragma warning restore IDE0005

namespace OpenAvalon.Desktop;

/// <summary>
/// The texts of the application menu on macOS and of the file dialog on Linux that do not come from the program, in the
/// languages below, and in English for the others. {0} is the name of the application.
/// </summary>
internal sealed record DesktopTexts(
    string About,
    string Services,
    string Hide,
    string HideOthers,
    string ShowAll,
    string Quit,
    string OpenFile,
    string SaveFile,
    string SelectFolder,
    string OpenAsReadOnly)
{
    private static readonly Dictionary<string, DesktopTexts> s_texts = new(StringComparer.OrdinalIgnoreCase)
    {
        ["en"] = new("About {0}", "Services", "Hide {0}", "Hide Others", "Show All", "Quit {0}", "Open File", "Save File", "Select Folder", "Open as read-only"),
        ["cs"] = new("O aplikaci {0}", "Služby", "Skrýt {0}", "Skrýt ostatní", "Zobrazit vše", "Ukončit {0}", "Otevřít soubor", "Uložit soubor", "Vybrat složku", "Otevřít jen pro čtení"),
        ["de"] = new("Über {0}", "Dienste", "{0} ausblenden", "Andere ausblenden", "Alle einblenden", "{0} beenden", "Datei öffnen", "Datei speichern", "Ordner auswählen", "Schreibgeschützt öffnen"),
        ["es"] = new("Acerca de {0}", "Servicios", "Ocultar {0}", "Ocultar otros", "Mostrar todo", "Salir de {0}", "Abrir archivo", "Guardar archivo", "Seleccionar carpeta", "Abrir como de solo lectura"),
        ["fi"] = new("Tietoja: {0}", "Palvelut", "Kätke {0}", "Kätke muut", "Näytä kaikki", "Lopeta {0}", "Avaa tiedosto", "Tallenna tiedosto", "Valitse kansio", "Avaa vain luku -tilassa"),
        ["fr"] = new("À propos de {0}", "Services", "Masquer {0}", "Masquer les autres", "Tout afficher", "Quitter {0}", "Ouvrir un fichier", "Enregistrer le fichier", "Sélectionner un dossier", "Ouvrir en lecture seule"),
        ["hu"] = new("A(z) {0} névjegye", "Szolgáltatások", "{0} elrejtése", "Többi elrejtése", "Összes megjelenítése", "Kilépés a(z) {0} alkalmazásból", "Fájl megnyitása", "Fájl mentése", "Mappa kiválasztása", "Megnyitás csak olvasásra"),
        ["it"] = new("Informazioni su {0}", "Servizi", "Nascondi {0}", "Nascondi altre", "Mostra tutte", "Esci da {0}", "Apri file", "Salva file", "Seleziona cartella", "Apri in sola lettura"),
        ["ja"] = new("{0} について", "サービス", "{0} を非表示", "ほかを非表示", "すべてを表示", "{0} を終了", "ファイルを開く", "ファイルの保存", "フォルダーの選択", "読み取り専用で開く"),
        ["ko"] = new("{0}에 관하여", "서비스", "{0} 가리기", "기타 가리기", "모두 보기", "{0} 종료", "파일 열기", "파일 저장", "폴더 선택", "읽기 전용으로 열기"),
        ["nl"] = new("Over {0}", "Voorzieningen", "Verberg {0}", "Verberg andere", "Toon alles", "Stop {0}", "Bestand openen", "Bestand opslaan", "Map selecteren", "Openen als alleen-lezen"),
        ["no"] = new("Om {0}", "Tjenester", "Skjul {0}", "Skjul andre", "Vis alle", "Avslutt {0}", "Åpne fil", "Lagre fil", "Velg mappe", "Åpne skrivebeskyttet"),
        ["pl"] = new("{0} – informacje", "Usługi", "Ukryj {0}", "Ukryj pozostałe", "Pokaż wszystkie", "Zakończ {0}", "Otwieranie pliku", "Zapisywanie pliku", "Wybieranie folderu", "Otwórz tylko do odczytu"),
        ["pt"] = new("Acerca de {0}", "Serviços", "Ocultar {0}", "Ocultar outras", "Mostrar tudo", "Sair de {0}", "Abrir ficheiro", "Guardar ficheiro", "Selecionar pasta", "Abrir só de leitura"),
        ["pt-BR"] = new("Sobre {0}", "Serviços", "Ocultar {0}", "Ocultar outros", "Mostrar Tudo", "Encerrar {0}", "Abrir arquivo", "Salvar arquivo", "Selecionar pasta", "Abrir como somente leitura"),
        ["ro"] = new("Despre {0}", "Servicii", "Ascunde {0}", "Ascunde restul", "Afișează toate", "Închide {0}", "Deschidere fișier", "Salvare fișier", "Selectare folder", "Deschidere doar în citire"),
        ["ru"] = new("О приложении {0}", "Службы", "Скрыть {0}", "Скрыть остальные", "Показать все", "Завершить {0}", "Открытие файла", "Сохранение файла", "Выбор папки", "Открыть только для чтения"),
        ["sv"] = new("Om {0}", "Tjänster", "Göm {0}", "Göm övriga", "Visa alla", "Avsluta {0}", "Öppna fil", "Spara fil", "Välj mapp", "Öppna skrivskyddat"),
        ["tr"] = new("{0} Hakkında", "Servisler", "{0} Uygulamasını Gizle", "Diğerlerini Gizle", "Tümünü Göster", "{0} Uygulamasından Çık", "Dosya Aç", "Dosyayı Kaydet", "Klasör Seç", "Salt okunur aç"),
        ["zh-Hans"] = new("关于 {0}", "服务", "隐藏 {0}", "隐藏其他", "全部显示", "退出 {0}", "打开文件", "保存文件", "选择文件夹", "以只读方式打开"),
        ["zh-Hant"] = new("關於 {0}", "服務", "隱藏 {0}", "隱藏其他", "顯示全部", "結束 {0}", "開啟檔案", "儲存檔案", "選取資料夾", "以唯讀方式開啟"),
    };

    internal static DesktopTexts Current => ForCulture(CultureInfo.CurrentUICulture);

    internal static DesktopTexts ForCulture(CultureInfo culture)
    {
        for (CultureInfo current = culture; current.Name.Length != 0; current = current.Parent)
        {
            // Norwegian is "nb" or "nn" on a system, and .NET has "no" as their parent only on Windows.
            string name = current.Name is "nb" or "nn" ? "no" : current.Name;
            if (s_texts.TryGetValue(name, out DesktopTexts? texts)) return texts;
        }

        return s_texts["en"];
    }
}
