# MHCommander — poznámky k projektu

Pracovní zadání a stav. Až bude aplikace hotová, přibude vedle toho `README.md`
v angličtině, stejně jako u LANtesteru.

## Co děláme

Odlehčenou obdobu Total Commanderu — dvoupanelový správce souborů, ovládaný
hlavně z klávesnice, se stejnými funkčními klávesami, na jaké je člověk zvyklý.
Žádné pluginy, žádné FTP. Z archivů jen ZIP: balení (Alt+F5) a procházení v panelu
jen pro čtení (Enter na `.zip`, F5 z něj rozbalí). Jen to, co se denně používá.

## Stejný design jako LANtester a AccuInfo

Projekt `C:\Claude\netstress` (LANtester) je vzor, přebíráme z něj technologii,
paletu, patičku a způsob buildu. Detaily jsou v `CLAUDE.md`.

| Věc | Jak |
|---|---|
| Technologie | C# / .NET Framework 4.8, WinForms, kód psaný ručně (žádný designer) |
| Výstup | jeden samostatný `.exe` kolem 260 kB; 4.8 je součástí Windows, nic se neinstaluje |
| Jazyk UI | angličtina |
| Patička okna | vlevo `v.1.0.0` (z assembly), vpravo `(C) MHSW.NET` |
| Build | `build.ps1` → `dist\MHCommander.exe` |

## Rozvržení okna

```
ovládací panel     Refresh | Up | Root | Swap panels | Same folder    [ ]Show hidden [x]Dark mode
levý panel                            pravý panel
  volba disku + volné místo             volba disku + volné místo
  cesta (aktivní panel modře)           cesta
  seznam souborů                        seznam souborů
  info řádek                            info řádek
stavový řádek      hlášky a chyby
funkční klávesy    F1 Help | F3 … F10
patička            v.1.0.0                          (C) MHSW.NET
```

Sloupce seznamu jsou `Name | Ext | Size | Date | Attr`, jméno a přípona jsou
rozdělené stejně jako v Total Commanderu (`build.ps1` → `build` + `ps1`).
Adresáře jsou tučně a nahoře, skryté a systémové soubory ztlumeně, označené
soubory červeně.

## Ovládání

| Klávesa | Co dělá | Stav |
|---|---|---|
| F1 | okno s přehledem klávesových zkratek | hotovo |
| Tab | přepne aktivní panel | hotovo |
| Enter | vejde do adresáře, soubor spustí přes shell; `.zip` otevře v panelu jako složku; zástupce (`.lnk`) na složku nebo ZIP otevře cíl v panelu (`Shortcut.PanelTarget`, čte se mimo UI vlákno), zástupce na program spustí | hotovo |
| Backspace | o adresář výš | hotovo |
| Space | označí / odznačí položku pod kurzorem | hotovo |
| Insert | označí a posune kurzor dolů | hotovo |
| numerická `*` | invertuje označení | hotovo |
| Alt+F1 / Alt+F2 | rozbalí výběr disku levého / pravého panelu | hotovo |
| Ctrl+P, Ctrl+L, klik na lištu cesty | napsat cestu ručně — i `\\server` nebo `\\server\share`; lišta má tooltip, tlačítko `Path...` bylo zrušeno jako duplicitní | hotovo |
| Ctrl+D | oblíbené složky: menu pod lištou cesty, 1–9 skočí, „Add current folder…“, „Edit favorites…“ (přidat, upravit, smazat, pořadí) | hotovo |
| Alt+←, Alt+→ | historie panelu, zpět a vpřed; zpět postaví kurzor na složku, ze které se odešlo (`FilePanel.GoBack/GoForward`, jen po dobu běhu) | hotovo |
| Alt+↓ | posledních 20 složek panelu pod lištou cesty, 1–9 skočí; přežije restart (`LeftRecentN=` / `RightRecentN=` v INI) | hotovo |
| Shift+F4 | nový soubor: jméno (předvyplněné `new.txt`), vytvoří se a otevře v editoru podle pravidel F4; existující se jen otevře | hotovo |
| Ctrl+R, F2, F9 | znovu načte panel | hotovo |
| Ctrl+U | prohodí panely | hotovo |
| Ctrl+← | otevře cestu aktivního panelu ve druhém | hotovo |
| F3 | prohlédne soubor (obrázek jako obrázek, text, binárka hexa); Ctrl+F hledá, F3 další, W zalamuje, A/H/I přepne na text/hex/obrázek. Obrázky: JPG, PNG, GIF, BMP, TIFF, ICO přes GDI+; HEIC, HEIF, WebP, AVIF, JXR přes WIC (WPF `BitmapDecoder`, kodeky z Windows – HEIC potřebuje HEIF Image Extensions **a** HEVC Video Extensions ze Store, bez HEVC hlásí chybu 0xC00D5212 a prohlížeč nabídne klávesou S stránku ve Store) (`PictureDecoder`). Zmenšené do okna, nikdy nezvětšené, otočené podle EXIF / `System.Photo.Orientation`. Šipky vlevo/vpravo (i PgUp/PgDn, Space/Backspace, Home/End) listují obrázky aktivního panelu v jeho pořadí, po zavření stojí kurzor na posledním. Po stranách pruhy s náhledem předchozího a následujícího obrázku a klávesou šipky, klik na pruh taky listuje; sousedé se dekódují na pozadí (vlastní STA vlákno kvůli WIC), dekódované zůstávají jen aktuální a dva sousední (`ImageView`) Formátovaný pohled (D, otevře se rovnou, `Previews` v `DocumentPreview.cs` a `FileFacts.cs`, bez nainstalovaných programů): DOCX/ODT text s nadpisy, odrážkami, tabulkami po řádcích a tučným/kurzívou (jen DOCX); PPTX/ODP text po snímcích; EPUB text kapitol podle spine (HTML rozebírané regexem, XML parser padá na entitách); RTF jak je, na bílém „papíře“; JSON a XML odsazené (do 8 MB); EXE/DLL/SYS verze, PE hlavička (x86/x64/ARM64, GUI/konzole, .NET) a podpis (jen zobrazený, neověřený); CER/CRT/DER/PEM platnost, subjekt, vydavatel, klíč, SAN, otisky; TTF/OTF/TTC vzorník (GDI+ neumí OTF s CFF obrysy). Co se nepodaří přečíst, spadne do text/hex s důvodem ve stavovém řádku. **Čtení běží na vlastním STA vlákně** (okno hned ukáže „Reading …“, Esc funguje vždy; výsledek s generací, zastaralý se zahodí; první čtení až v `OnLoad`, jinak BeginInvoke nemá handle a rychlý výsledek se ztratí). Stropy: text 16 MB, hex 1 MB, obrázek 256 MB souboru a dekódovaný nejvýš 4096 px delší strana, JSON/XML 8 MB, RTF 16 MB, písmo 64 MB, certifikát 1 MB; ZIP dokumenty se před otevřením ověří (signatura na začátku a konec archivu v posledních 64 kB) – `ZipArchive` jinak prohledává celý soubor pozpátku (3 GB nul = minuty). Ověřeno na 3 GB souborech. | hotovo |
| F4 | otevře soubor v editoru podle přípony — pravidla „maska → program“ jako vnitřní asociace v TC (pravé tlačítko → **Editors for F4…**, `EditorRuleN=` v INI), ostatní `Editor=` (výchozí Notepad); `%1` v parametrech je soubor | hotovo |
| F5 | kopírovat (dialog s cílem a volbou `Parallel`) | hotovo |
| Alt+F7 | hledání souborů: maska, složka, podsložky, velikost, datum a **text uvnitř** (`SearchForm.FileContains`: po 1 MB s překryvem; UTF-16 podle BOM nebo nul, jinak UTF-8 a u textu s diakritikou i ANSI 1250; Match case; složky se při hledání textu vynechají) | hotovo |
| Alt+F5 | zabalit označené do ZIPu — dialog jako F5, výchozí cíl je druhý panel a jméno podle položky (u víc položek podle složky); F2 balí na pozadí | hotovo |
| F6 | přesunout / přejmenovat (v rámci svazku okamžitě) | hotovo |
| Shift+F6 | přejmenovat přímo v seznamu | hotovo |
| Ctrl+M | hromadné přejmenování označených (`MultiRename.cs`): maska jména a přípony (`[N]`, `[N2-5]`, `[E]`, `[C]`, `[YMD]`, `[hms]`, `[P]`), hledat/nahradit, velikost písmen, čítač od/krok/číslic; živý náhled, kolize (stejné nové jméno, jméno už ve složce, nepovolený znak) červeně a Rename je pak zakázané. Jména, která si mění místa, jdou přes dočasné jméno. Bez undo | hotovo |
| F7 | nový adresář | hotovo |
| F8, Del | smazat do koše; v dotazu Enter = Delete (natrvalo Enter = Cancel), **F2 = mazání na pozadí** (nejdřív viditelné počítání souborů, pak průběh po souborech s pruhem ve stavovém řádku, klik na průběh zastaví, panel se průběžně obnovuje, co nejde smazat, se vypíše na konci); na síťovém disku a flashce dotaz varuje, že tam koš není | hotovo |
| Shift+F8, Shift+Del | smazat natrvalo | hotovo |
| Ctrl+H | ukázat / schovat skryté a systémové soubory | hotovo |
| F10 | konec | hotovo |
| klik na hlavičku sloupce, Ctrl+F3…F6 | řadí (jméno, přípona, velikost, datum), podruhé otočí směr; šipka v hlavičce. Podle velikosti: složky bez známé velikosti (nespočítané, „no access“) stojí vždy za spočítanými podle jména, směr na ně nemá vliv (`FsEntry.SizeKnown`) | hotovo |
| písmena | rychlé hledání — skok na další jméno, které jimi začíná (nativní chování `ListView`) | hotovo |
| Ctrl+S | filtr seznamu maskou (`*.cs`, `report*`, část jména; víc masek mezerou); Enter nechá, Esc zruší | hotovo |
| Ctrl+PgUp / Ctrl+PgDn | o adresář výš / do adresáře pod kurzorem | hotovo |
| Shift+↑/↓ | označuje při pohybu | hotovo |
| Ctrl+A, numerická `+` / `-` | označit vše / označit / odznačit podle masky | hotovo |
| Space na adresáři, Alt+Shift+Enter | spočítá velikost adresáře (všech adresářů) místo `<DIR>`; kam účet nesmí vůbec, tam je červeně `no access` a `!` místo nuly a stavový řádek poradí Switch to admin; částečně nepřístupná má součet a `!` | hotovo |
| Ctrl+C, Ctrl+X, Ctrl+V | soubory do schránky / ze schránky, ve formátu Exploreru (`CF_HDROP` + `Preferred DropEffect`) | hotovo |
| Ctrl+Shift+C | plné cesty jako text | hotovo |
| tažení myší | mezi panely i z/do Exploreru; Shift přesouvá, jinak kopie; pád na adresář v seznamu míří do něj | hotovo |
| Ctrl+Enter, Ctrl+Shift+Enter | jméno / plná cesta položky do příkazového řádku | hotovo |
| Ctrl+E | historie příkazového řádku jako menu pod řádkem, nejnovější nahoře, 1–9 vloží příkaz do řádku (nespustí ho) | hotovo |
| Ctrl+T | konzole v aktuální složce (Windows Terminal, jinak PowerShell) | hotovo |
| dlaždice `>_` na konci příkazového řádku | PowerShell jako správce ve složce aktivního panelu (`ShellButton`, `MainForm.OpenAdminShell`); složka jde jako `Set-Location`, protože povýšený proces startuje v System32 | hotovo |
| Alt+Enter | vlastnosti souboru (shellový dialog) | hotovo |
| pravé tlačítko, Shift+F10, Apps | kontextové menu se vším výše | hotovo |

## Kontrola aktualizací

Při startu se program jednou zeptá www.mhsw.net na novější verzi (posílá jen název,
verzi a build Windows), výsledek jde do stavového řádku a verze v patičce se stane
odkazem na stažení. Server si dotazy počítá jako spuštění aplikace — viz statistiky
webu. Vypíná se pravým tlačítkem (**Check for updates at start**) nebo `CheckUpdates=0`
v INI; **Check for updates now** se zeptá hned. Podrobnosti a pravidla v `CLAUDE.md`.

## Síťové cesty a výměnné disky

Cestu jde napsat ručně (Ctrl+P nebo klik na lištu cesty) — to je jediný způsob,
jak se dostat na `\\server\share`, protože žádné písmeno disku ji nezastupuje.
Rozepíše se i `%TEMP%`. Napsané `\\server` samotné vypíše sdílené složky, které
server nabízí (`WNetOpenEnum` v `src\NetPath.cs`); `..` z kořene sdílené složky
vede zpátky na server. Volné místo se u UNC ptá přes `GetDiskFreeSpaceEx`,
`DriveInfo` umí jen písmena.

Seznam disků se přestavuje, až když se změní kořen panelu, když se rozbalí, a
když Windows pošlou `WM_DEVICECHANGE` (`MainForm.OnDeviceChange`, zprávy chodí
v salvě, proto se čeká 400 ms, než se usadí). Vytažený flashdisk tak z nabídky
zmizí sám a panel, který na něm stál, se odsune na nejbližší živý adresář.

## Telefon na kabelu (MTP, `src\Portable.cs`)

Telefon, tablet nebo fotoaparát připojený kabelem Windows nepřipojí jako disk — nemá
písmeno ani cestu, existuje jen ve jmenném prostoru shellu pod „Tento počítač“. Panel
ho vidí jako cestu `mtp:\Galaxy S21\Internal storage\DCIM` (zařízení a složky podle
zobrazovaných jmen, stejně jako v Průzkumníku). Co to umí a jak:

- **Výpis** jde přes automatizační objekty `Shell.Application` (pozdní vazba přes
  `dynamic`, odkaz na `Microsoft.CSharp` je v GAC, vedle exe nic nepřibývá). Práce se
  zařízením jde na **dvě trvalá STA vlákna s frontou** (`Portable.Lane`): výpisy na
  jedno, kopírování, mazání, hledání položek a seznam zařízení na druhé, takže kopie
  nečeká na minutový výpis. Trvalá schválně: shell dává všem vláknům tytéž objekty
  telefonu a když vlákno, které je použilo, skončí, CLR uvolní jejich obaly ostatním
  pod rukama („Objekt COM, který byl oddělen od podkladové obálky RCW“ — stalo se při
  třídění během čtení a při obnově panelu po kopírování). Nic se neuvolňuje ručně
  (`Release` je prázdné), `Shell.Application` singleton není (ověřeno). Cesta ke složce se chodí od „Tento počítač“ po úrovních; parsovací
  jména složek, které už byly vidět, se cachují a složka se pak otevře jedním
  `NameSpace()`. Jméno s příponou se bere z parsovacího jména (zobrazované jméno
  příponu skrývá podle nastavení Průzkumníka), velikost z `System.Size` (`Size` je
  32bitový), volné místo úložiště ze `System.FreeSpace`/`System.Capacity`.
- **Položku předává shellu jako PIDL**, ne parsovací jméno: jména, která automatizace
  hlásí (`::{20D04FE0-…}\\?\usb#…\SID-{…}\{id}`), `SHCreateItemFromParsingName`
  odmítne s E_INVALIDARG na všem pod zařízením (Pixel i HONOR, ověřeno 2026-10-31).
  `FolderItem` i `Folder` ale odpovídají na `IPersistFolder2::GetCurFolder` (a
  `IParentAndItem`; `IPersistIDList` ne), `Portable.IdOf` z toho udělá `pidl:<base64>`
  v `FsEntry.ShellPath` a `ItemFor` ho vrátí přes `SHCreateItemFromIDList`. Disková
  cesta dál projde parsovacím jménem.
- **F5/F6 oběma směry, F7, F8** dělá shellový `IFileOperation` (ručně deklarované
  COM rozhraní, pořadí členů je vtable), stejný motor jako Průzkumník: ukáže svůj
  dialog průběhu a konfliktů, umí přerušit, kopíruje i do zařízení. Vlastník dialogu
  je hlavní okno, operace běží na vlastním vlákně, okno zůstává použitelné; jedna
  operace na zařízení naráz (`MainForm._shellBusy`). Jediná položka na jméno, které
  neexistuje, dostane to jméno (jako na disku). Mazání je bez koše a bez druhého
  dotazu shellu (`FOF_NOCONFIRMATION`), ptá se `DeleteDialog` v ostřejší podobě.
- **Enter, F3 a F4 na souboru** ho nejdřív stáhnou shellem (`IFileOperation`, u velkého
  videa je vidět dialog průběhu) do `%TEMP%\MHCommander\<PID>\device\<náhodná složka>\` a
  otevřou kopii (`MainForm.FetchFromDevice`); F4 to řekne, uložené změny zůstanou na
  disku. Složka se smaže při zavření programu.
- **Nejde:** Shift+F4, Shift+F6, Alt+F7, Alt+F5, Alt+Enter, Ctrl+C/X, Ctrl+T, příkazový
  řádek, výpočet velikosti složky, tažení myší ze zařízení. Všechno to hlásí stavový
  řádek („copy it to a disk first“).
- Zařízení jsou v nabídce disků za disky (`[device]`), hledají se při každé
  přestavbě nabídky mimo UI vlákno. `WM_DEVICECHANGE` přijde i pro telefon; panel,
  který na vytaženém telefonu stál, se odsune na systémový disk.
- **Ozkoušeno na Pixel 10 Pro a HONOR View20** (2026-10-31). Co se ukázalo:
  parsovací jména položek jsou objektová ID (`{6AE6196F-…}`), ne jména souborů —
  jméno s příponou dává `FolderItem.Name` samo; `NameSpace(parsovací jméno)` vrací
  `null`, takže se vždy chodí po úrovních (cache `ShellPaths` zkratku nikdy netrefí);
  `FolderItem.ModifyDate` je prázdné, datum dává `ExtendedProperty("System.DateModified")`
  v UTC. **Velká složka:** Pixel vydá prvních ~1 130 položek za 1,5 s a pak každou další
  po 30 s (čeká se na telefon, Explorer to jen nedává vidět); HONOR 10 000 fotek za
  100 s. Proto `Portable.List` prochází položky **enumerátorem** (`Each`, nikdy
  `Count`/`Item(i)` — `Item(i)` na zařízení začíná od začátku, kvadraticky) a časovačem
  posílá panelu, co už došlo (`partial`): první stránka hned, info řádek „Reading...
  N files found“, obnova řidší, čím je seznam delší (přestavba 10 000 řádků každých
  400 ms UI vlákno zamrazila na minuty). Opuštění složky čtení zastaví (`cancelled`);
  vlákno ještě dočeká položku, na které stojí. Označení během čtení se přenáší podle
  jména (`CarryMarks`); jméno pro kurzor (Backspace z podsložky) se hledá v každé
  dávce, dokud nedorazí (`landed`).
- **F8 odmítne úložiště zařízení** („Interní úložiště“, SD karta — položky přímo pod
  zařízením): shell by je vzal jako položku a mazal celý telefon. Stalo se při
  automatizovaném testu 2026-10-31 — aplikace si při zavření uložila poslední cestu
  (kořen zařízení), scénář začal jinde, než čekal, a stiskl Delete naslepo; uživatel
  to stihl vypnout, nic se nesmazalo. **Skripty, které na telefonu mažou, nepouštět;
  testovat jen F7 a kopírování do vlastní složky, a vždy se napřed podívat, kde panel
  stojí.** Dialog F5/F6 u telefonu nenabízí Parallel ani F2 Background (shellový engine
  kopíruje po jednom a má vlastní okno).
- **Po operaci se telefon znovu nečte.** `MainForm.ReloadPanels(touched)` obnoví
  diskové panely vždy, panel na zařízení jen když je jeho složka mezi dotčenými — a
  dotčená je jen při neúspěchu nebo zrušení (stav nejistý). Při úspěchu se panel upraví
  na místě: F7 a kopie do telefonu přidají řádky (`FilePanel.AddEntries`, podle jmen
  a velikostí zdrojů, bez PIDL — další operace na nich si položku najde podle jména),
  mazání a přesun z telefonu řádky odeberou (`RemoveEntries`). Kopie z telefonu, mazání
  na disku ani příkaz z řádku panel na telefonu nesahají. Ověřeno na HONORu: kopie
  z Camery během čtení (čtení běží dál), F7, kopie do složky, mazání souboru i složky.

## Vzhled

Dva režimy, přepínač **Dark mode** vpravo nahoře. Tmavý je výchozí. Přepnutí
obarví celé okno včetně lišt a tlačítek, ne jen panely. Detaily v `CLAUDE.md`.

Od verze po 1.0.5 dotahuje tmavý režim i to, co dřív kreslil systém světle: titulek
oken a dialogů, zaškrtávátka, výběr disku a ukazatele průběhu (modré místo zelených).
Aktivní panel má kolem sebe modrou záři, řádek s kurzorem modrý proužek a tlačítka
se pod myší zvýrazní. Náhled „před a po“ vznikl nejdřív na prototypu v kopii
zdrojáků, uživatel ho schválil. Ostatní aplikace MHSW.NET tohle zatím nemají.

## Kopírování a přesun (F5, F6)

Nejde přes shell, ale přes `CopyFileEx` (`src\CopyEngine.cs`) — dává průběh po
bajtech, jde zrušit a na Windows 8+ umí předat práci serveru, když zdroj i cíl
leží na stejném SMB share. Soubory nad 64 MB se kopírují s
`COPY_FILE_NO_BUFFERING`, aby nevyplavily systémovou cache.

`CopyJob` běží na vlákně a jen přičítá čítače, `ProgressForm` je čte časovačem
10× za sekundu; překreslovat okno po každém souboru stojí víc než kopírování samotné.
Každé kopírující vlákno má svůj `CopySlot` a v okně vlastní řádek s vlastním pruhem —
na paralelním běhu je tak vidět, co se zrovna přenáší a kolik souborů jde najednou. Dotaz na přepis je jediná výjimka, ta jde přes `Invoke` zpátky do UI.

Checkbox **Parallel** pustí několik souborů najednou (fronta + tolik úloh, kolik
je jader, nejvýš 8). Na síťovém disku a flashce je to znát, protože tam rozhoduje
latence na soubor; na jednom lokálním disku to nepomůže, proto je to volba a ne
výchozí chování. Poslední nastavení si drží `AppOptions.ParallelCopy` (do
restartu, jako všechno ostatní).

**F6** používá stejný engine. Když zdroj i cíl leží na stejném svazku (ptá se
`GetVolumePathName`, ne porovnáním písmen — do složky může být namountovaný jiný
disk), je to `MoveFileEx`, tedy přejmenování: složka s 10 GB se přesune okamžitě
a nečte se ani bajt. Přes disky je to kopie a po ní smazání — maže se jen to, co
prokazatelně dorazilo na druhou stranu (`_moved`), pak se odstraní prázdné zdrojové
složky odspodu; složka, ve které něco zůstalo (přeskočený nebo chybný soubor), se
nechá být. Jedna položka mířící na jméno, které ještě neexistuje, je přejmenování,
jako F6 v Total Commanderu.

Volné místo se kontroluje po sečtení stromu, ještě před prvním bajtem
(`CopyJob.AskSpace` → `ProgressForm.HasRoom`): když se to nevejde, přijde dotaz
s výchozím Ne. Ctrl+V a drop jdou stejnou cestou jako F5 — `MainForm.RunTransfer`
je společná část od kontrol po souhrn.

**Kopírování na pozadí:** buď rovnou z dialogu F5/F6 tlačítkem **F2 Background**
(okno průběhu se vůbec neotevře, `ProgressForm.StartInBackground`),
nebo tlačítkem **Background** v okně průběhu, které okno schová a úloha běží dál; ve stavovém řádku vpravo je průběh textem i modrým pruhem (`_jobBar`,
`ThinBar` s `BarHeight = 8`; `MainForm.UpdateJobStatus`, 2× za sekundu) a klik na
něj okno vrátí, už nemodálně. Dotaz na přepis nebo na místo okno
vytáhne samo (`ProgressForm.ComeBack`). Zavření aplikace s běžící úlohou se zeptá,
na Ano úlohy zastaví a okno zavře, až doběhnou (`_closeWhenIdle`). Dvě pasti, na
které se při psaní narazilo:
- `ShowDialog` po skončení modální smyčky **zruší handle** okna. Úloha proto hlásí
  konec a ptá se přes hlavní okno (`ProgressForm.Ui`), ne přes své.
- Schování modálního okna WinForms bere jako zavírání a volá `OnFormClosing` — o chvíli
  později, ne během `Hide()`. Pojistka „zavírá se před koncem → zastav úlohu“ se proto
  vynechá, když je okno skryté a bylo posláno do pozadí.

**Pauza** (kopírování, přesun i balení; mazání ji nemá): tlačítko **Pause / Resume** v okně
průběhu a u každého řádku v okně Background jobs, obojí přes `ProgressForm.TogglePause`.
`CopyJob.GoOn()` je jediná brána — čeká, dokud pauza trvá, a vrací `false` po Cancel; nová
smyčka v enginu se má ptát přes ni, ne přes `Cancelled`. Uprostřed souboru čeká přímo v callbacku
`CopyFileEx`, takže se po Resume nic nekopíruje znovu, ale soubor zůstává v cíli otevřený.
Když se během pauzy ztratí síť, chytí to po Resume `WaitForNetwork` a soubor jde od začátku.
Rychlost se počítá bez pauzy (`PausedFor`). Spánek z nečinnosti je zakázaný i během pauzy.

**Zbývající čas** (`TimeLeft.cs`): okno průběhu, řádek v Background jobs a stavový řádek, když
běží jediná úloha. Počítá se z rychlosti za posledních 20 s, ne z průměru od začátku, a mění se
jednou za vteřinu; první 3 s je „estimating…“. Zbytek dává `CopyJob.LeftBytes` — bez přeskočených a
chybných souborů. Během pauzy, přípravy a ve frontě se neukazuje, po výpadku sítě začíná znovu.
Odhad je po bajtech: hromada drobných souborů na konci ho prodlouží, až když na ni dojde.

**Příprava je vidět:** než se pohne první soubor, ukazuje okno průběhu, Background jobs i stavový
řádek `CopyJob.Stage` („Counting files…“, „Creating folders… x of y“) — na vytížené síti to trvá
minuty a samotné 0 % vypadalo, že se úloha nespustila.

**Fronta:** **F3 Queue** v dialogu F5/F6/Alt+F5 (`JobStart.Queue`). Úloha jde na pozadí jako
u F2, ale `CopyJob.Run` se nespustí (`ProgressForm.Queued`), dokud běží jiné kopírování,
přesun nebo balení — i v okně, i spuštěné později než ona; mazání frontu nedrží, pozastavená
úloha ano. Další v pořadí pouští `MainForm.StartNextQueued` z `FinishTransfer`, schválně ještě před
hláškou o chybách, ať fronta nestojí na nepotvrzeném OK. V Background jobs i v okně průběhu má
čekající úloha místo Pause tlačítko **Start now**. Rušit vždy přes `ProgressForm.Cancel`, ne
`Job.Cancel` — čekající úloha by jinak nikdy neskončila. Ctrl+V a drop dialog nemají, do fronty nejdou.

**Bez spánku během práce:** dokud běží kopírování, přesun, balení nebo mazání
(`_running` není prázdné), `MainForm.KeepAwake` drží `SetThreadExecutionState(
ES_CONTINUOUS | ES_SYSTEM_REQUIRED)` — Windows neusne z nečinnosti, obrazovka zhasnout
smí. Důvod: po uspání uprostřed kopírování se disk nebo síť nemusely probrat, kopie
visela uvnitř Windows a MHC nešel ani zavřít. Zavřené víko nebo ruční Uspat to
nepřebije, to je volba uživatele.

**Pojistky proti ztrátě dat** (z revize kódu, 1.1.2):
- Alt+F5 odmítne archiv, který je jednou z balených položek (`a.zip` → `a.zip` by ho
  nahradil prázdným archivem); výchozí jméno se v tom případě změní na `a packed.zip`.
- F5/F6/Ctrl+V/drop odmítne dvě položky stejného jména (z výsledků hledání v
  Exploreru) — druhá by přepsala první a přesun by smazal oba zdroje.
- F6 junction/symlinku složky na jiný disk se odmítne (kopie přes odkaz a mazání přes
  něj by vyprázdnily skutečnou složku). V rámci disku se přesune odkaz sám.
  Odkazy uvnitř stromu se nenásledují a hlásí se jako „left out“.
- Přepis cíle s atributem hidden/system (`desktop.ini`, `Thumbs.db`) — `ClearBlocking`
  shodí read-only, hidden i system, jinak CopyFileEx hlásí access denied.
- Změna jen velikosti písmen (`docs` → `Docs`) přes F6 i Shift+F6 jde přes
  `MoveFileEx`; `Directory.Move` to odmítá jako „stejnou cestu“.
- Koš: `FOF_WANTNUKEWARNING`, jinak shell potichu maže natrvalo, co se do koše nevejde.
- Kontroly cíle, F7, Shift+F4, přejmenování, start (minulá složka) a zpráva o změně
  zařízení sahají na disk mimo UI vlákno (`MainForm.OffUi`, `FilePanel.NavigateWhenPicked`).

Souhrn, znovunačtení panelů a chybový dialog dělá `MainForm.FinishTransfer` na
`ProgressForm.Completed`, ať kopírování sledoval kdokoli.

**Víc úloh najednou** (kopírování i mazání na pozadí): stavový řádek je sečte po
druzích („2 jobs: 9 % – deleting 16 692 of 180 000 files, copying 3 of 10 files – click
for details“) a klik otevře okno **Background jobs** (`BackgroundJobs.cs`) s řádkem,
odpočtem a pruhem pro každou úlohu a tlačítkem Stop (mazání) nebo Pause a Show (kopírování).
**Konec úlohy na pozadí** se na 8 s ohlásí vpravo ve stavovém řádku vlastním štítkem
(`MainForm.Announce`: „✓ Deleted "x"“ modře, zastavení nebo chyby červeně), i když ještě
běží jiná úloha; souhrn vlevo zůstává.

**Panely se plní během kopírování:** `MainForm.RefreshRunningCopies` každých 1,5 s
tiše obnoví panel, který ukazuje cíl (u přesunu i zdroj) — jen když od minula
přibyl hotový soubor a jen když předchozí čtení už doběhlo (`FilePanel.Reading`),
jinak by se na pomalém share čtení navzájem přerušovala. Po konci přijde ještě jedno
obnovení cíle za 2 s (`_lateRefresh`) a u síťového cíle (UNC nebo namapovaný disk)
další za 11 s (`_netRefresh`): SMB klient drží výpis složky v mezipaměti až 10 s
(`DirectoryCacheLifetime`) a první čtení hned po kopírování vrátí starý obsah —
stalo se to uživateli při kopírování na Z:. Obnovení téže složky přenáší
označení a spočítané velikosti složek podle jména (`FilePanel.Navigate`, `carry`),
takže co si uživatel během kopírování na pozadí označí, nezmizí. Tiché obnovení
nebliká „Reading...“.

## Balení do ZIPu (Alt+F5)

Je to `CopyJob` v dalším režimu (`CopyJob.Archive`, konstruktor s cestou archivu), takže
má stejné okno průběhu, pozadí (F2 v dialogu), okno Background jobs i souhrn jako F5.
Dialog je `CopyDialog.ForPacking`: místo Parallel věta o tom, co jde dovnitř. Výchozí
cíl je druhý panel, jméno podle položky (`report.txt` → `report.zip`, složka → její
jméno), u víc položek podle složky, ve které leží. Napsaná existující složka znamená
„tam, pod nabízeným jménem“, chybějící `.zip` se doplní.

Píše `System.IO.Compression.ZipArchive` — je součástí .NET Frameworku (GAC), vedle exe
nic nepřibude. Jeden zapisovaný proud, takže jeden worker. Jména uvnitř jsou relativní
(označená složka je nejvyšší úroveň), každá složka má vlastní záznam, aby se vrátila
i prázdná. Diakritika jde jako UTF-8 s příznakem. Fotky, videa, archivy a Office
soubory (`CopyJob.Packed`) jdou bez komprese — deflate by na nich jen pálil čas. Datum
mimo rozsah ZIPu (1980–2107) se ořízne, jinak by zápis spadl. Soubor zamčený jiným
programem se přeskočí a vypíše v chybách; čte se se sdílením `ReadWrite | Delete`.

Zapisuje se do `jméno.zip.part` a na konci se přejmenuje na `jméno.zip`. Zrušení nebo
chyba (plný disk, spadlý share) `.part` smaže, takže nezůstane půlka archivu, a
přepisovaný archiv zůstane ten starý. Existující archiv vyvolá stejný dotaz jako
kopírování; jiná odpověď než Overwrite úlohu zastaví. Archiv zabalený do sebe sama
(cíl uvnitř balené složky) se vynechá. Po dokončení dostane nový archiv kurzor.

## ZIP v panelu (Enter na `.zip`)

Jako v Total Commanderu: Enter nebo Ctrl+PgDn na `.zip` ukáže jeho obsah v panelu.
Cesta panelu pokračuje za archivem (`C:\data\fotky.zip\2024\červen`), takže Backspace,
historie, Ctrl+P i zapamatovaná cesta fungují beze změny; Backspace z kořene archivu
vrátí kurzor na `.zip`. Cestu rozpozná `ZipFolder.TrySplit` — část končící `.zip`, která
je na disku **soubor** (složka jménem `x.zip` zůstane složkou). Řádky mají `FsEntry.InArchive`.

Obsah archivu se čte jednou (`ZipFolder.Load`) a drží se, dokud se soubor nezmění
(velikost a čas), takže chození po složkách uvnitř nečte archiv znovu. Složky, které
v archivu nemají vlastní záznam, se doplní z cest souborů a dostanou datum nejnovějšího
souboru pod sebou. Jména bez příznaku UTF-8 (Explorer, staré packery) se čtou v OEM
kódové stránce (852 na české Windows) — ozkoušeno na `čeština.txt`. Názvy s `..`,
dvojtečkou nebo absolutní cestou se vynechají (zip slip).

**Jen pro čtení.** F3, F4 a Enter na souboru ho rozbalí do `%TEMP%\MHCommander\<PID>\zip`
(maže se při ukončení, jako kopie z telefonu) a pracují s kopií — co editor uloží, do
archivu nejde. F5 rozbalí označené do druhého panelu (vždy do složky, každá položka pod
svým jménem) na pozadí, průběh ve stavovém řádku; soubory, které už v cíli jsou, se
pro všechny najednou zeptají Yes = přepsat / No = přeskočit / Cancel. Rozpracovaný soubor
se při chybě smaže. Space a Alt+Shift+Enter sečtou složku z obsahu archivu, nic se
nerozbaluje. F6, F7, F8, Shift+F4, Shift+F6, schránka, Alt+F5, Alt+Enter, Alt+F7,
Ctrl+T a příkazový řádek uvnitř archivu odmítnou hláškou ve stavovém řádku (`MainForm.InArchive`);
kopírování, vložení i drop **do** archivu taky. Tažení myší z archivu nezačne.
Šifrované a jiné než deflate/stored položky `ZipArchive` neumí — chyba přijde do stavového řádku.

## Dlouhé cesty (> 260 znaků, `src\LongPath.cs`)

.NET Framework 4.8 posílá dlouhou cestu Windows tak, jak je, a bez manifestu
`longPathAware` a politiky `LongPathsEnabled` ji Windows odmítne („část cesty nebyla
nalezena“) — ověřeno, i když je politika v registru zapnutá. Prefix `\\?\` funguje
všude, proto každé volání, které může dostat dlouhou cestu, jde přes
`LongPath.Prefix` (od 248 znaků, kratší se nechá být). Co vidí uživatel (lišta cesty,
`FsEntry.FullPath`, hlášky), zůstává bez prefixu: cesty položek se skládají
`Path.Combine(složka, info.Name)`, ne z `FullName`, které by prefix neslo dál.

Prefix dostal výpis panelu, velikost složky (Space), F3, Shift+F6, F7, Shift+F4, F5/F6
včetně procházení zdroje, Alt+F5, hledání (Alt+F7), schránka a drop. Na stromu hlubokém
352 znaků **ozkoušené** jsou výpis (Ctrl+P), Space, F3, F5 a Alt+F5; ostatní jen
přečtené v kódu. Mazání po souborech (natrvalo, na pozadí) prefix mělo už předtím
(`FileOps.Prefixed`). **Neřešené:** koš — jde přes `SHFileOperation`, které s dlouhými
cestami nejspíš neporadí (nezkoušeno); a co volá shell nebo cizí program (Enter na
souboru, F4, Alt+Enter, ikona vlastního `.exe`) — tam rozhoduje ten program.
PowerShell 5.1 běží se starým zpracováním cest, testovací data v hloubce proto zakládá
Git Bash (`mkdir -p`).

## Volby, které přežijí restart (`src\Settings.cs`)

`MHCommander.ini` vedle exe — obyčejné `klíč=hodnota`, UTF-8, čísla invariantně.
Když složka vedle exe nejde zapsat (Program Files), jde do
`%APPDATA%\MHSW.NET\MHCommander.ini` a stavový řádek to jednou řekne. Soubor je
volitelný: bez něj platí výchozí hodnoty, takže pravidlo „nic nesmí vyžadovat soubor
vedle exe" platí dál. Ukládá se při každé změně přepínače a při zavření okna.

Drží: režim, skryté soubory, Parallel, polohu a velikost okna (jen když ještě leží na
některém monitoru), poměr splitteru, poslední cestu a řazení obou panelů, `Editor=`
pro F4 a pravidla editorů podle přípony (`EditorRuleN=masky|program|parametry`), jestli už padl dotaz na nabídku Start (`StartMenuOffered`) a posledních 20
příkazů z příkazového řádku. Šířky sloupců ne — ty se měří
z písma.

## Nabídka Start a hlavní panel (`src\StartMenu.cs`)

Připnout se na hlavní panel samo exe nemůže — API chce identitu balíčku a token,
který Microsoft dává jen partnerům; Firefox a Chrome k tomu mají token nebo
nedokumentovaná rozhraní Exploreru, na která se tu nesahá. Aplikace proto umí
zástupce v nabídce Start (`%APPDATA%\Microsoft\Windows\Start Menu\Programs\MHCommander.lnk`,
přes `IShellLink`, bez práv správce), odkud je připnutí jedno kliknutí. Pracovní
složka zástupce je profil uživatele — na ní otevře levý panel.

Při prvním spuštění se jednou zeptá (`StartMenuOffered` v INI); když zástupce už
existuje, neptá se. Kdykoli jindy: kontextové menu → **Add to Start menu**, což
zástupce i přepíše na aktuální umístění exe. `tools\ui-drive.ps1` zakládá INI se
`StartMenuOffered=1`, aby dotaz neblokoval testy.

## Příkazový řádek

Řádek pod panely: vlevo cesta aktivního panelu jako prompt (nejvýš třetina šířky,
pak výpustka), vpravo vstup. **Psaní v seznamu padá rovnou do řádku** jako v TC:
`FileList.OnKeyPress` pošle první znak přes `TypedToCommandLine`, řádek dostane fokus
a zbytek textu se píše už do něj. Space dál označuje, AltGr (Ctrl+Alt, na české
klávesnici `\`, `@`, `{`) se počítá jako psaní. Rychlé hledání, které dřív patřilo
písmenům, je teď na **Alt+písmena** (`FileList.QuickSearch`): písmena do sekundy
tvoří jednu předponu, stejné písmeno znovu skočí na další shodu. Nativní hledání
`ListView` je vypnuté tím, že `OnKeyPress` znaky spolkne. **Alt+písmeno přichází jako
`WM_SYSCHAR` a z té WinForms `KeyPress` nedělá** (v `Control.WndProc` není), nezpracovaná
jde do `DefWindowProc` a jen pípne — proto ji bere `FileList.WndProc` sám. Ověřeno
v 1.1.2, do té doby rychlé hledání nefungovalo.
`cd`, `cd ..` a samotné `X:` řeší aplikace navigací panelu (dceřiný `cmd` by změnil
adresář jen sobě). Ostatní jde `cmd.exe /c` v aktuální složce; konzolový program
probleskne jako v TC, řádek začínající mezerou pustí `cmd /k` a okno nechá. Po
doběhnutí se oba panely znovu načtou. Up/Down listuje historii, Ctrl+E ji ukáže
jako menu (`MainForm.ShowCommandHistory`), Esc vyčistí, Tab vrátí fokus do seznamu.

Cíl u F5/F6 a Alt+F5 s lomítkem na konci (`D:\new\`) je vždy složka — vytvoří se
a položka jde dovnitř; bez lomítka je neexistující jméno u jedné položky nové jméno
(přejmenování jako v TC).

## Filtr (Ctrl+S)

Info řádek panelu se přepne na textové pole, stejně jako lišta cesty na Ctrl+P.
Panel drží plný výsledek čtení (`_all`) a do seznamu dává jen to, co maska pustí,
takže se disk nečte znovu. Adresáře projdou vždy — filtr hledá soubory, ne cestu
ven. Aktivní filtr je vidět modře v info řádku (`filter *.cs: 12 files … (300 hidden)`),
změna adresáře ho zruší. Masku převádí `src\Wildcard.cs` (i pro numerické ±).

## Co přijde dál

1. (Porovnání složek Shift+F2, historie Alt+←/→/↓, Shift+F4, záložky Ctrl+D, Alt+F5
   a dlouhé cesty už jsou. Porovnání pracuje s tím, co panely už načetly
   (`FilePanel.AllEntries`), takže telefon nečte znovu; viz `MainForm.CompareFolders`.)
2. Rozbalení ZIPu (Alt+F9) — když bude potřeba; stejná cesta jako Alt+F5 opačným směrem.

Verze 1.0.3 je ostrá — schránka (Ctrl+C/V mezi panely), přejmenování, filtr,
kódování v prohlížeči a příkazový řádek jsou ozkoušené na testovacích datech a v
`dist`. Drop sdílí cestu s Ctrl+V (`RunTransfer`), samotné tažení myší a kontrola
volného místa na plném disku zatím ručně ozkoušené nejsou. Skript, který aplikaci prožene klávesami
a udělá screenshoty i na zamčené ploše, je `tools\ui-drive.ps1` (viz `CLAUDE.md`).
Při dalších úpravách engine (`src\CopyEngine.cs`) ale platí dál: zkoušej jen na
testovacích datech v dočasné složce, nikdy ne na skutečném obsahu disku.

## Otevřené otázky

- Má `..` v kořeni disku ukazovat seznam disků, jako to dělá Total Commander?
  Teď se v kořeni `..` vůbec nezobrazuje.
- Ikony se tahají ze shellu a cachují podle přípony. U `.exe` a `.lnk` se čte
  ikona z každého souboru zvlášť — u složky s tisíci `.exe` to může být pomalé.
  Zatím to nevadí, kdyžtak omezit.
- Vlastní editor pro F4 psát nebudeme: F4 volá editor, který si uživatel zvolí podle
  přípony (Editors for F4…), třeba UltraEdit pro `*.txt *.htm`.
- Má se `Del` chovat jinak, když je kurzor na adresáři s obsahem — ptát se zvlášť,
  nebo stačí to, co ukáže shell?
