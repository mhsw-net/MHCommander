# MHCommander

Odlehčený dvoupanelový správce souborů ve stylu Total Commanderu — dvě okna vedle
sebe, ovládání z klávesnice, stejné funkční klávesy. Zadání a stav funkcí jsou
v `PROJECT.md` — přečti si ho.

## Design — drž se ho

Všechny aplikace MHSW.NET vypadají stejně. Vzhled a konvence nevymýšlej, přebírej.
Kostra okna už v `src\MainForm.cs` je — stavěj na ní, nepřepisuj ji.

- **C# / .NET Framework 4.8, WinForms, kód psaný ručně.** Žádný designer, žádné
  `.resx`, ovládací prvky se vytvářejí v kódu. Cílem je 4.8 schválně: je součástí
  Windows 10 1903 a všech Windows 11, takže exe běží bez instalace runtime a váží
  ~260 kB místo 47 MB, které stál self-contained .NET 10.
- **Výstup je jeden samostatný `.exe`** — `dist\MHCommander.exe`, nic vedle něj.
  `dotnet publish` vedle exe pokládá `MHCommander.exe.config`, který jen opakuje
  verzi CLR, na kterou exe stejně spadne sám; `build.ps1` ho proto maže. **Nic, co
  přibude, nesmí vyžadovat soubor vedle exe** — proto se třeba PerMonitorV2 nastavuje
  manifestem a ne přes `app.config`.
- **Co 4.8 nemá a kód si to doplňuje sám:** `IsExternalInit`, `RequiredMemberAttribute`
  a `CompilerFeatureRequiredAttribute` jsou v `src\Polyfill.cs`, jinak neprojde `init`
  a `required`. Dál v kódu nepoužívej `Math.Clamp`, rozsahy (`s[..n]`), `Span`,
  `stream.ReadExactly`, `string.Join(char, …)`, `StartsWith(char)` ani
  `ApplicationConfiguration.Initialize()` — nic z toho v 4.8 není.
- **UI je anglicky.** Komentáře v kódu taky anglicky.
- **Patička dole je povinná a vypadá takhle:** poslední řádek okna, vlevo verze
  (`v.1.0.0`, čte se z assembly, ne natvrdo), vpravo `(C) MHSW.NET`. Šedý text
  8 pt, řádek vysoký 30 px, odsazení 8 px zespodu — jinak se text ořízne.
  Hotové je to v `MainForm.BuildFooter()`.
- **Barvy jsou v `src\Theme.cs` a nikde jinde.** Nejsou to konstanty, ale properties,
  protože aplikace umí tmavý i světlý režim — kreslicí kód si je přečte znovu při
  každém překreslení. Nikdy nepiš RGB trojici přímo do controlu; když nějaká barva
  chybí, přidej ji do `Theme` v obou režimech. Poplach `192,57,43` a akcent
  `52,152,219` jsou stejné v obou.
- **Tmavý režim dotahuje i to, co kreslí systém** (`src\Chrome.cs`). Tady se
  MHCommander od ostatních aplikací MHSW.NET odchýlil — až se to bude přenášet,
  vzor je tady:
  - Každý dialog dědí z **`ThemedForm`**, ne z `Form` — dostane tmavý titulek, na
    Windows 11 zaoblené rohy a v tmavém režimu tenký modrý okraj (DWM atributy,
    `Chrome.Apply`). `MainForm` je `public`, proto volá `Chrome.Apply` sám
    v `OnHandleCreated` a v `ApplyTheme`.
  - Zaškrtávátko je **`ThemeCheck`**, ne `CheckBox` — systémové má ve tmavém režimu
    světlý čtvereček. Ukazatel průběhu je **`ThinBar`**, ne `ProgressBar` — systémový
    je zelený na světle šedé. Rozbalovací seznam projde **`Chrome.ThemeCombo`** (tmavý
    systémový motiv `DarkMode_CFD`); plochý combobox si nechá světlý okraj.
  - Tlačítko je **`ThemeButton`**, ne `Button`: zaoblené, pod myší světlejší s modrým
    okrajem, modrý okraj má i tlačítko pro Enter (`AcceptButton`). Barvy čte při
    kreslení, přepnutí režimu stačí `Invalidate()`. Velikost si měří z textu a
    `Padding` (výchozí 10/3), takže je malé a na 150 % se neořízne. `KeyCap = true`
    kreslí „F5 Copy“ jako klávesu v akcentu a název — lišta funkčních kláves.
  - Aktivní panel má modrý rámeček (`FilePanel.Active`) a kolem něj záři, kterou kreslí
    `MainForm.PaintGlow` do okrajů `SplitContainer`u; řádek s kurzorem modrý proužek vlevo.
- **Rozvržení okna:** kořenový `TableLayoutPanel`, jeden sloupec — ovládací panel
  (40 px), panely na `Percent 100`, příkazový řádek (28 px), stavový řádek (22 px),
  lišta funkčních kláves (34 px) a patička (30 px). Čísla jsou jen zástupná, skutečné
  výšky měří `ApplyMetrics()`.
- **HTML report** (až bude potřeba): samostatný soubor, inline CSS a inline SVG,
  otevře se offline, respektuje světlý i tmavý motiv čtenáře, patička odkazuje na
  `https://mhsw.net`. Vzor je `C:\Claude\netstress\src\ReportBuilder.cs`.

## Ikona

`src\app.ico` je ikona aplikace — dva panely na tmavé destičce, aktivní panel má
modrý akcent. Je v ní všech sedm velikostí (16 až 256), malé jako 32bit DIB,
256 jako PNG. Zapojená je dvakrát: `<ApplicationIcon>` dává ikonu `.exe` souboru
a `<EmbeddedResource>` ji přidá do assembly, odkud si ji berou okna přes
`AppIcon.Apply()`. Obojí musí ukazovat na stejný soubor.

Nekresli ji ručně — generuje ji `tools\make-icon.ps1` z palety v `Theme.cs`.
Když se ikona má změnit, uprav skript a spusť ho; vypadne z něj i přehledový
obrázek se všemi velikostmi, na kterém se dá zkontrolovat, že je čitelná i v 16 px.

## Konvence

- Verze se mění na jednom místě: `<Version>` v `src\MHCommander.csproj`.
- **„Připrav do distribuce"** — když to uživatel řekne, udělej pokaždé tohle, v tomhle
  pořadí:
  1. Do `CHANGELOG.md` zapiš nahoru novou sekci s číslem verze, datem a odrážkami
     všeho, co se od minulé verze změnilo (uživatelsky, ne po souborech). Tvar je
     pevný, protože sekci čte web: `## verze – RRRR-MM-DD`, pod tím `### cs` a
     `### en`, v každé titulek (první řádek), souhrn (odstavec) a odrážky. Vzor je
     v hlavičce `CHANGELOG.md`.
  2. Zvedni `<Version>` o jedna na posledním místě (`1.0.2` → `1.0.3`). Větší skok
     (`1.1.0`) **nikdy** z vlastního rozhodnutí, jen když ho uživatel řekne — ani
     když je dávka změn velká.
  3. `.\build.ps1`, spustit, screenshot — patička musí ukazovat novou verzi.
  4. Ověř, že v `dist` je jen `MHCommander.exe` (žádný `.ini` z testování).
  5. Propsat na web `C:\Claude\mhsw`: zkopíruj `dist\MHCommander.exe` do
     `C:\Claude\mhsw\downloads\` a spusť
     `C:\Claude\mhsw\release.ps1 .\downloads\MHCommander.exe -Changelog C:\Claude\utility\mhcommander\CHANGELOG.md`
     (z adresáře webu). Skript zapíše verzi, velikost, hash, `changes` i záznam
     do Novinek z changelogu a přegeneruje stránky. Když verze v changelogu
     nesouhlasí s exe, skončí chybou — to je schválně.
     **Sekci „Stav: verze …“ na stránce aplikace skript nepřepíše** — je to ruční
     text v `C:\Claude\mhsw\src\mhcommander\index.html` (`id="state"`, cs i en).
     Přepiš nadpis na novou verzi, přidej nahoru odstavec „Co přinesla verze …“
     / „What version … brought“ (starší nech pod ním) a spusť `python build.py`
     z adresáře webu.
  6. Nahrání na hosting dělá uživatel sám (FTP); říct mu, co se změnilo:
     `downloads/MHCommander.exe`, `assets/js/apps.js`, `index.html`, `en/`,
     `mhcommander/`, `download/`, `sitemap.xml`, `llms*.txt`. `download/`
     (stránka Ke stažení) nese verzi i datum a snadno se zapomene.
     `downloads/MHCommander.ini` (zbyde po spuštění exe z webu) nenahrávat.
  Mezi distribucemi se `<Version>` nemění, i když se dělá víc změn.
- Podpis `(C) MHSW.NET` je konstanta `MainForm.Copyright`, jinde ho neopisuj.
- Čísla do SVG, JSON a jiných strojových formátů formátuj **vždy** s
  `CultureInfo.InvariantCulture`. Do textu pro uživatele naopak patří formát podle
  jeho locale — na to je `Format.Bytes()`.
- Dlouhé operace nepatří do UI vlákna: `Task.Run` a výsledek zpět přes `BeginInvoke`.
  Čtení adresáře to tak dělá (`FilePanel.Navigate`) — pomalá síťová cesta nesmí
  zmrazit okno. Každé čtení má generaci, starší výsledek se zahodí.
- Chyby patří do stavového řádku (`MainForm.Say`), ne do `MessageBox` u každé
  maličkosti. `MessageBox` jen tam, kde uživatel musí rozhodnout.
- Nativní volání (P/Invoke): struktury předávané do wide API musí mít
  `[StructLayout(..., CharSet = CharSet.Unicode)]`, jinak se řetězce marshalují
  jako ANSI a API vrací nesmyslné chyby. Viz `src\ShellIcons.cs`.
- Textové soubory s diakritikou needituj přes PowerShell `Get-Content`/`Set-Content`
  — 5.1 čte UTF-8 bez BOM jako ANSI a text zdvojeně zakóduje. Piš je přímo.

## Motiv a volby

Přepínač **Dark mode** mění `Theme.Mode`, což vyvolá `Theme.Changed`. WinForms se
sám nepřebarví — každé okno a panel musí mít `ApplyTheme()`, které projde své
controly a nastaví barvy znovu (`MainForm.ApplyTheme`, `FilePanel.ApplyTheme`,
`FileList.ApplyTheme`). **Když přidáš control, přidej ho i tam**, jinak po přepnutí
zůstane v barvách starého režimu. Dialogy se otevírají čerstvé, ty stačí obarvit
v konstruktoru.

`ListView` hlavičku samotné `Invalidate()` nepřekreslí — proto `FileList.ApplyTheme()`
volá `LayoutColumns()`, změna šířky sloupce hlavičku překreslit donutí.

Volby, které sdílí oba panely, jsou v `AppOptions` (`ShowHidden`, `ParallelCopy`).
Mění se přes checkbox nebo Ctrl+H, po změně se oba panely znovu načtou.

Co má přežít restart, jde přes `Settings` (`src\Settings.cs`) do `MHCommander.ini`
vedle exe, s fallbackem do `%APPDATA%\MHSW.NET`. `Program.Main` ho načte **před**
vytvořením okna a nastaví `Theme.Mode` a `AppOptions` dřív, než se kdokoli přihlásí
k `Changed`. `MainForm.SaveOptions` ukládá při každé změně přepínače,
`OnFormClosing` doplní okno, splitter, cesty a řazení. Soubor je volitelný — bez něj
platí výchozí hodnoty, takže pravidlo o jediném souboru vedle exe platí dál. **Nová
volba = property v `Settings`, řádek v `Load()` i `Save()`.** Formát je ruční
`klíč=hodnota`; JSON v 4.8 bez balíčku není a nestojí za to.

Kontextové menu (`ContextMenuStrip` v `MainForm.BuildMenu`) kreslí `ThemeRenderer`,
který si barvy bere z `Theme` při každém vykreslení — přepnutí režimu nic dalšího
nepotřebuje. Stejný renderer použij pro každé další menu.

## Kontrola aktualizací (a jediné spojení ven)

Při startu se aplikace **jednou** zeptá `https://www.mhsw.net/update.php?app=mhcommander&v=…&os=…`,
jestli není novější verze (`src\UpdateCheck.cs`, spouští se z `MainForm.Reveal`). Server
odpoví `{version, url}` z katalogu webu a zároveň si dotaz započítá jako jedno spuštění —
to je jediný způsob, jak poznat, že program někdo používá. Pravidla:

- **Posílá se jen název programu, verze a číslo buildu Windows.** Nic jiného tam nikdy
  nepřidávej — přesně tohle slibuje nápověda F1 (`HelpForm.Updates`), podstránka na webu
  (`C:\Claude\mhsw\src\mhcommander\index.html`, sekce `id="privacy"`) a stránka
  „Je MHSW bezpečné?“. Když se cokoli změní, změň všechny tři texty.
- Běží na pozadí (`Task.Run`), timeout 5 s, každá chyba se spolkne. Doména zatím neběží
  a hosting bez PHP vrátí 404 — obojí musí projít bez jediné hlášky.
- Výsledek jen do stavového řádku a do patičky (verze se stane odkazem na stažení). Nic
  se nestahuje, žádný MessageBox.
- Vypnutí: pravé tlačítko → **Check for updates at start: on/off** (`Settings.CheckUpdates`,
  v ini `CheckUpdates=0`). **Check for updates now** se zeptá hned a odpoví i když je vše aktuální.
- **Test bez serveru:** do ini vedle exe dej `UpdateUrl=http://127.0.0.1:8765/update.php`
  a pusť si lokální stub, který vrátí `{"version":"9.9.9","url":"https://www.mhsw.net/mhcommander/"}`.
  Odkaz z odpovědi se otevře jen když vede na `mhsw.net` (`UpdateCheck.TrustedPrefixes`).
- Serverová část je `C:\Claude\mhsw\update.php` + statistiky (`stats-lib.php`,
  `statistika.php`), popsané v README webu. Nahrávají se jednou, ne při každém vydání.

## Mazání a jiné destruktivní operace

Jdou přes shell (`FileOps.Delete` → `SHFileOperation`), ne přes `File.Delete`. Díky
tomu funguje koš, ukáže se známý průběhový dialog a zamčený soubor hlásí to co
Explorer. `SHFileOperation` se volá **z UI vlákna schválně** — chce vlastnící okno
a sám si pumpuje zprávy.

Ptát se musí aplikace sama (`DeleteDialog`: do koše Enter = Delete — přání uživatele,
jde to vrátit; natrvalo Enter = Cancel), shellu se předává
`FOF_NOCONFIRMATION`, ať se uživatel neptá dvakrát. Bez `FOF_ALLOWUNDO` je to
nevratné — to je Shift+Del a má vlastní, ostřejší dotaz.

**Mazání na pozadí** (F2 v dotazu): `DeleteJob` na vlastním STA vlákně. Nejdřív
spočítá soubory (živě, `FoundFiles`), pak maže. Kde **není koš** — Shift+Del, síťový
disk, flashka (`FileOps.NoRecycleBinReason`) — maže sám **soubor po souboru**
podle seznamu, který si udělal při počítání (`Plan`: síť se čte jen jednou, atributy
jsou z výpisu, žádný dotaz navíc na soubor), takže pruh jde plynule a zastavení je
okamžité. **Na síťovém disku 8 souborů najednou** (`Parallel.ForEach`, `Workers`);
SMB čeká na odezvu, ne na linku. Na lokálním disku jedno vlákno — HDD by jen víc
skákal. Složky se mažou až po souborech, od nejhlubší. Paralelní mazání je bez
testu na skutečné síti — uživatel si ho změří sám. Do koše na lokálním
disku jde položka po položce přes shell (`FileOps.DeleteSilently`, `hwnd = 0`,
`FOF_SILENT | FOF_NOERRORUI`); během položky pruh animuje (`ThinBar.Marquee`).
Proč ne shell i bez koše: na síťovém disku `SHFileOperation` smaže složku se 100 000
soubory jako **jednu** nepřerušitelnou položku — pruh stál na 0 %, nešlo to zastavit
a program nešel zavřít (stalo se uživateli na `\\10.0.0.1`). Propojené složky
(junction, symlink) se nikdy neprocházejí, maže se jen odkaz. Na síťovém disku a flashce
dotaz červeně varuje, že koš tam není. Klik na průběh ve stavovém řádku mazání zastaví.

**Dialog s dotazem na smazání: fokus musí začínat na tlačítku, které je
`AcceptButton`** (do koše Delete, natrvalo Cancel). Tlačítko s fokusem bere Enter
dřív než `AcceptButton`; když fokus dostalo první tlačítko v řadě (Background), Enter
spustil mazání na pozadí místo zrušení — při testu tak testovací složka odešla do koše.
Předvybrané tlačítko se nastavuje přes `ActiveControl`, **ne přes `TabIndex`**: šipky
chodí po tlačítkách v pořadí `TabIndex`, takže to musí být pořadí na obrazovce zleva
doprava, jinak šipka vlevo z Cancel skočí na konec řady (uživatel si všiml). Auto-repeat klávesy (bit 30 v `lParam`) mazání nepotvrzuje, jinak by
podržené Del potvrdilo dotaz, který samo otevřelo.

## Rozměry a DPI — čti, než začneš sahat na rozvržení

Aplikace musí vypadat správně při 100, 125 i 150 % škálování. **Nikdy nepiš výšku
řádku ani šířku sloupce natvrdo v pixelech** — na škálovaném displeji se rámec
zmenší, ale text ne, a obsah se ořízne.

- Výšky řádků počítá `MainForm.ApplyMetrics()` a `FilePanel.ApplyMetrics()` z
  `TextRenderer.MeasureText` skutečného písma plus odsazení přes
  `LogicalToDeviceUnits()`. Volají se při startu a znovu při změně DPI
  (`OnDpiChanged`, `OnDpiChangedAfterParent`). Hodnoty v konstruktoru jsou jen
  zástupné, ať má `TableLayoutPanel` s čím začít.
- Šířky sloupců seznamu měří `FileList.ApplyMetrics()` z nejširší hodnoty, která se
  v nich může objevit (`2026-09-10 16:08`, `999 999 999 999` — soubory mají přesné
  bajty až do terabajtu), ne z odhadu. Sloupec Size se měří **obyčejným** písmem:
  soubory jsou obyčejně, tučné součty složek jsou nad 1 MB zkrácené. Tučně měřená
  patnáctimístná hodnota byla o 31 px širší a výchozí okno (1180 px) na 125 % dostalo
  v panelu se svislým posuvníkem i vodorovný.
- Forma má `AutoScaleMode.Dpi` a `AutoScaleDimensions = 96,96`. Bez toho se okno na
  125 % displeji vytvoří zmenšené na 0,8× a všechno se ořízne.
- DPI-awareness dělá `src\app.manifest` (PerMonitorV2), ne `app.config` — viz pravidlo
  o jednom souboru výš. WinForms na .NET Frameworku kvůli tomu **nevyvolá**
  `OnDpiChanged`, takže `MainForm.WndProc` si bere `WM_DPICHANGED` rovnou z fronty,
  přesune okno na rozměr, který Windows navrhnou, a zavolá `ApplyMetrics()`.
  `OnDpiChanged` tam zůstává jako pojistka, kdyby config někdy přibyl.
- Sloupec `Name` bere zbytek šířky **o pixel míň**, než je klientská plocha. Když
  padne přesně na ni, seznam vytáhne vodorovný posuvník. Zbývá-li víc, hlavička si
  ten pruh vykreslí sama systémovou barvou — ve tmavém motivu je to bílý čtvereček.

**Okno nápovědy (F1) je vyšší než obrazovka 1080p** a roluje. Vnější `TableLayoutPanel`
v `HelpForm` proto **není** `Dock = Fill` — dokovaný potomek má vždy přesně velikost klientské
plochy, `AutoScroll` by neměl co rolovat a konec okna (Support, Close) se jen ořízl.
`OnLoad` přidá šířku svislého posuvníku (jinak vyskočí i vodorovný), `OnShown` vrátí
rolování nahoru (fokus na Close ho posune o pár řádků dolů).

**Screenshoty dělej DPI-aware.** PowerShell je ve výchozím stavu DPI-unaware a
Windows mu vracejí zmenšené souřadnice, takže snímek ukazuje něco jiného, než vidí
uživatel. V testovacím skriptu je potřeba `SetProcessDpiAwarenessContext(-4)`; když
je plocha zamčená, `CopyFromScreen` selže a je nutné použít `PrintWindow` s
`PW_RENDERFULLCONTENT`. Hotové je to v `tools\screenshot.ps1` (`-Title`, `-ProcId`
nebo `-Handle`; popup menu se najde jako okno procesu bez titulku).

**Ovládání aplikace při testu, i na zamčené ploše** (`tools\ui-drive.ps1`):
`SendKeys` a `SetForegroundWindow` na zamčené ploše (RDP, `LogonUI` běží) nedělají
nic. Funguje `PostMessage` `WM_KEYDOWN`/`WM_CHAR` přímo do controlu, který má fokus
(`AttachThreadInput` + `GetFocus`), modifikátory se na dobu stisku nastaví přes
`SetKeyboardState` na připojené frontě — WinForms je čte přes `GetKeyState`, takže
Ctrl+S i Shift+F6 dojdou správně. Checkbox a tlačítka: `BM_CLICK` do jejich okna
(`EnumChildWindows` podle textu). `PostMessage` deklaruj s `CharSet.Unicode`, jinak
se `WM_CHAR` s diakritikou ořízne na bajt. Skripty s českým textem ukládej s BOM —
5.1 je jinak čte jako ANSI (viz pravidlo výš).

### Posuvníky seznamu

`ListView` roztáhne hlavičku na celou šířku okna včetně pruhu pod svislým
posuvníkem a rozsah vodorovného rolování počítá z ní — naměřeno: sloupce 542,
klientská plocha 543, rozsah 563. Vodorovný posuvník by tak svítil vždy, když je
vidět svislý. `FileList.WndProc` proto při `WM_NCCALCSIZE` a `WM_NCPAINT` odebírá
`WS_HSCROLL`, **ale jen když se sloupce vejdou** — v úzkém panelu posuvník zůstane
a jde rolovat. Odebírat ho jen při `WM_NCCALCSIZE` nestačí: control si styl vrací
bez přepočtu rámu a svislý posuvník se pak kreslí zkrácený s rohem pod sebou.

Šířka posuvníku se bere z `GetDpiForWindow` + `GetSystemMetricsForDpi`.
`Control.DeviceDpi` na .NET Frameworku hlásí 96 i na 125 % a vyšlo by 17 px místo 21.

Tmavé posuvníky dělá `SetWindowTheme(..., "DarkMode_Explorer")` ve
`FileList.ApplyScrollBarTheme` (Windows 10 1809+, starší zůstanou světlé). Jiný motiv
nepoužívej — `DarkMode_CFD` i `DarkMode_ItemsView` nechají posuvník bílý (vyzkoušeno).
`DarkMode_Explorer` ale kreslí oddělovače sloupců i do prázdné plochy pod posledním
řádkem, proto ji `FileList.PaintEmptyArea` po každém `WM_PAINT` přetře barvou pozadí.
Světlý režim dostane `null` = výchozí motiv, jaký seznam měl vždycky.

Při testování **neposílej do cizího procesu zprávy s ukazatelem** (`LVM_GETVIEWRECT`,
`LVM_GETITEMRECT` …) — ukazatel míří do paměti testovacího skriptu a aplikace na
tom spadne. Bezpečné jsou `GetScrollInfo`, `GetWindowLong`, `LVM_GETCOLUMNWIDTH`.

## Kreslení seznamu souborů

`FileList` je `ListView` v režimu Details s `OwnerDraw`. **Celý řádek se kreslí
v `OnDrawItem`, sloupec po sloupci; `OnDrawSubItem` je záměrně prázdný.** Control
totiž `DrawSubItem` nevyvolá pro každý řádek při každém překreslení a rozházeným
řádkům pak chybí velikost a datum. Po změně šířky sloupců je nutné `Invalidate()`,
jinak se překreslí jen nově odkrytý pruh.

Kurzor (jeden vybraný řádek) a označené soubory jsou dvě různé věci, jako
v Total Commanderu: šipky hýbou kurzorem, Space a Insert označují. Označení drží
`FsEntry.Marked`, ne `ListView.SelectedIndices`.

## Build a ověření

- `.\build.ps1` → `dist\MHCommander.exe`.
- Po každé změně UI aplikaci **spusť a udělej screenshot**, ať je vidět, že se nic
  neořízlo a nepřekrývá. Samotný úspěšný build o vzhledu nevypovídá nic.
- Když `build.ps1` spadne na „Access to the path ... is denied", drží `.exe`
  běžící instance aplikace — zavři ji, nebo publikuj do dočasné složky.

## Pozor při testování

- `SplitContainer`: `Panel1MinSize` / `Panel2MinSize` a `SplitterDistance` se smí
  nastavit až když má control skutečnou šířku. Dřív to hodí výjimku a aplikace
  spadne hned při startu.
- Operace se soubory (kopírování, přesun, mazání) testuj **jen na testovacích
  datech** v dočasné složce, nikdy ne na skutečném obsahu disku.

## Pojistky z revize kódu (2026-12)

Vzešly z revize celého kódu a testů; když se na ta místa sahá, držet je:

- **Neošetřená výjimka neshazuje program.** `Program.Main` ji posílá do stavového řádku
  (`MainForm.ReportError`); vlákna prohlížeče mají vlastní `try/catch`, protože výjimka na
  holém vlákně by ukončila proces i s kopírováním na pozadí.
- **Odkaz (junction, symlink) pozná `LongPath.IsLink`, ne atribut `ReparsePoint`.** Ten mají
  i složky OneDrive (ověřeno na tomto stroji) a braly se pak jako odkaz: velikost vyšla malá
  a mazání na pozadí je nesmazalo. Rozhoduje bit name-surrogate v reparse tagu. Struktura
  `WIN32_FIND_DATA` má FILETIME jako dva `uint` – s `long` se pole posunou o 4 bajty a junction
  se přestane poznat (stalo se při psaní, zachytil to test).
- **`FilePanel._arrived` je složka, jejíž řádky jsou na obrazovce; `_current` je cíl čtení, které
  teprve běží.** „Kde panel byl“ (historie, přenos označení, návrat po neúspěchu) se bere z
  `_arrived`.
- **Statická pole se plní v pořadí zápisu.** `SessionCache` musí být v `MainForm` nad
  `DeviceCache`/`ArchiveCache`, jinak start spadne na inicializaci typu.
- **Dočasné kopie má každý proces své** (`%TEMP%\MHCommander\<PID>\device|zip`); při ukončení
  se smažou i složky po procesech, které už neběží.
- **Příkazový řádek:** `cmd /s /c "<řádek>"` (bez `/s` cmd strhne první a poslední uvozovku),
  na `\\server\share` přes `pushd … & popd` (cmd neumí UNC jako aktuální složku a spustil by
  příkaz ve `C:\Windows`). Enter v řádku s Ctrl vkládá jméno, nespouští.
- **Maska `*.*` znamená všechno**, i jména bez tečky (`Wildcard.One`).
- **F8/F6 na řádku ve výpisu `\\server` se odmítá** – řádek je celá sdílená složka.
- **Počty v souhrnu kopírování** jsou `CopyJob.Copied` a `CopyJob.Problems`, ne rozdíl jiných čítačů.
- **Hromadné přejmenování** se nejdřív zeptá disku na kolize (skryté soubory panel nevidí) a
  při chybě vrací zaparkované soubory z `.mhc-rename-…` na původní jména.
- **Rozbalení ze ZIPu** smí při chybě smazat jen soubor, který samo vytvořilo (`created`).
- **Ini se zapisuje přes `.tmp` a `File.Replace`.**
