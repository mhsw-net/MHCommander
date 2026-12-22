# MHCommander – změny

Nová verze vzniká na pokyn „Připrav do distribuce" (postup v `CLAUDE.md`). Nejnovější
nahoře. Soubor čte i web: `C:\Claude\mhsw\release.ps1 -Changelog` z nejnovější sekce
vyplní katalog (`changes`) a Novinky (`RELEASES`), proto má každá verze pevný tvar:

```
## 1.0.4 – 2026-10-01          verze a datum RRRR-MM-DD

### cs
Titulek pro Novinky (jeden řádek)

Souhrn pro Novinky, jedna dvě věty. (Volitelný; bez něj se použijí odrážky.)

- odrážka do „Co je nového" na kartě aplikace
- další odrážka

### en
Title for the news feed

Summary for the news feed.

- bullet for "What's new" on the app card
```

## 1.1.12 – 2026-12-22

### cs
Velká kontrola kódu: desítky oprav, bezpečnější operace a PowerShell jako správce

Celý program prošel revizí a testy. Opraveno je kolem třiceti chyb, několik z nich mohlo
poškodit data nebo program shodit. Přibylo tlačítko pro PowerShell se správcovskými právy
a velikost složek se chová poctivěji.

- Nové tlačítko na konci příkazového řádku otevře PowerShell jako správce ve složce
  aktivního panelu.
- Řazení podle velikosti už nepřehazuje složky, které nemají spočítanou velikost: zůstávají
  podle jména za spočítanými.
- Složka, do které účet nesmí, ukáže červeně „no access“ místo nuly a stavový řádek poradí
  přepnutí na správce.
- Složky OneDrive mají správnou velikost a jdou smazat na pozadí; dřív se braly jako odkaz.
- Maska *.* najde i jména bez tečky a složky (hledání Alt+F7, filtr Ctrl+S, označování).
- Chyba uvnitř programu už nikdy neshodí okno ani kopírování na pozadí, jen se ohlásí ve
  stavovém řádku. Opraven pád při počítání velikostí v ZIPu seřazeném podle velikosti.
- Druhé Ctrl+Enter už nespustí soubor pod kurzorem, jen znovu vloží jeho jméno.
- Rozbalení ze ZIPu nesmaže soubor, který v cíli už byl, když se položka nedá přečíst.
- Hromadné přejmenování při chybě vrátí původní jména a předem zkontroluje i skryté soubory.
- Příkazový řádek funguje ve složce \\server\share a správně předává jména s mezerou;
  Enter na dávkovém souboru ho spustí v jeho vlastní složce.
- Sdílenou složku ve výpisu serveru nejde omylem smazat ani přesunout celou.
- Program se nezavře uprostřed přenosu z telefonu nebo rozbalování ZIPu a dvě spuštěná okna
  si už nemažou dočasné soubory.
- Souhrn po kopírování a přesunu ukazuje správné počty; mazání na disku bez koše se už
  neptá dvakrát a nehlásí „do koše“.
- Prohlížeč F3: text se neusekne na nulovém znaku, velké soubory UTF-8 se nezobrazí rozsypaně,
  hledání najde i shodu na pozici kurzoru.
- Hledání textu přeskočí soubory uložené jen v cloudu, aby se nestahovaly; okno hledání má
  tmavý posuvník.
- Nastavení se ukládá bezpečně, výpadek při zápisu ho už nevymaže.

### en
A full code review: dozens of fixes, safer operations and PowerShell as administrator

The whole program went through a review and tests. About thirty bugs are fixed, several of
which could damage data or crash the program. There is a new button for an elevated
PowerShell, and folder sizes are more honest.

- A new button at the end of the command line opens PowerShell as administrator in the
  active panel's folder.
- Sorting by size no longer shuffles folders whose size has not been worked out: they stay
  in name order after the counted ones.
- A folder the account may not enter shows a red "no access" instead of zero, and the
  status line suggests switching to admin.
- OneDrive folders get their real size and can be deleted in the background; they used to
  be taken for links.
- The mask *.* also finds names without a dot and folders (Alt+F7 search, Ctrl+S filter,
  marking).
- An internal error no longer brings down the window or a background copy, it is reported
  in the status line. Fixed a crash when sizing folders in a ZIP sorted by size.
- A second Ctrl+Enter no longer runs the file under the cursor, it inserts its name again.
- Unpacking from a ZIP no longer deletes a file already at the destination when the entry
  cannot be read.
- Multi-rename puts the original names back after an error and checks hidden files up front.
- The command line works in a \\server\share folder and passes names with spaces correctly;
  Enter on a batch file runs it in its own folder.
- A whole share in a server listing can no longer be deleted or moved by mistake.
- The program does not close in the middle of a phone transfer or a ZIP extraction, and two
  open windows no longer delete each other's temporary files.
- The summary after a copy or move shows the right counts; deleting on a drive without a
  recycle bin no longer asks twice or says "to the recycle bin".
- F3 viewer: text is not cut at a NUL character, large UTF-8 files are not garbled, and
  find sees a match at the cursor.
- Text search skips files that exist only in the cloud, so they are not downloaded; the
  search window has a dark scrollbar.
- Settings are saved safely: an interrupted write no longer wipes them.

## 1.1.11 – 2026-12-14

### cs
Kopírování jde pozastavit, zařadit do fronty a ukazuje zbývající čas

Rozběhnuté kopírování teď zastavíte tlačítkem Pause, klidně uprostřed velkého souboru,
a po Resume pokračuje od stejného místa. Další kopírování můžete klávesou F3 zařadit do
fronty: začne samo, až ostatní doběhnou. A u každého je vidět, kolik minut a vteřin
přibližně zbývá.

- Tlačítko Pause / Resume v okně průběhu a u každého kopírování v okně Background jobs;
  platí i pro přesun a balení do ZIPu.
- F3 Queue v dialogu kopírování, přesunu a balení: úloha počká, až neběží žádné jiné
  kopírování. Start now ji spustí hned.
- Odhad zbývajícího času v minutách a vteřinách v okně průběhu, v okně Background jobs
  a ve stavovém řádku; platí i pro přesun a balení do ZIPu.
- Pozastavené a čekající úlohy jsou vidět ve stavovém řádku.
- Než se začne kopírovat, je vidět, co se děje: kolik souborů je spočítáno a kolik složek
  založeno, místo nehybných 0 %.
- Zakládání složek před kopírováním jde zrušit hned, ne až po poslední složce.

### en
Copying can be paused and queued, and shows the time left

A running copy now stops with the Pause button, even in the middle of a large file, and
Resume carries on from the same place. F3 puts another copy in the queue: it starts by
itself once the others are done. And each one shows roughly how many minutes and seconds
are left.

- A Pause / Resume button in the progress window and next to every copy in the Background
  jobs window; it works for moving and packing into a ZIP too.
- F3 Queue in the copy, move and pack dialogs: the job waits until no other copying is
  running. Start now runs it at once.
- An estimate of the time left in minutes and seconds in the progress window, the
  Background jobs window and the status line; for moving and packing into a ZIP too.
- Paused and waiting jobs show in the status line.
- Before the copying starts you can see what is going on: how many files have been counted
  and how many folders created, instead of a motionless 0 %.
- Creating folders before a copy can be cancelled at once, not only after the last folder.

## 1.1.10 – 2026-12-10

### cs
Kopírování přežije uspání notebooku a pomalá síť je vidět

Kopírování na síťový disk přes Wi-Fi už neskončí chybou, když se notebook uspí nebo
spojení na chvíli vypadne – počká, až se síť vrátí, a pokračuje. A když se složka na
pomalé síti načítá, panel to ukáže místo starého obsahu.

- Během kopírování a přesunu se počítač sám neuspí.
- Když spojení vypadne (uspání, výpadek Wi-Fi), kopírování až 3 minuty čeká, až se síť
  vrátí, rozdělaný soubor zkopíruje znovu a pokračuje; v okně průběhu je červeně vidět,
  že čeká. Když se síť nevrátí, skončí jednou zprávou místo desítek chyb.
- Soubor, který už v cíli je, se po výpadku nepřepíše bez dotazu.
- Při pomalém načítání složky (síťový disk přes Wi-Fi) panel ukáže točící se kolečko
  a „Reading…“ s cestou, místo aby nechal obsah předchozí složky.

### en
Copying survives a sleeping notebook, and a slow network shows

Copying to a network share over Wi-Fi no longer ends in errors when the notebook goes to
sleep or the connection drops for a moment – it waits for the network to come back and
carries on. And while a folder on a slow network is being read, the panel says so instead
of showing the old contents.

- The computer does not go to sleep on its own while copying or moving.
- When the connection drops (sleep, Wi-Fi outage), copying waits up to 3 minutes for it
  to come back, copies the interrupted file again and carries on; the progress window shows
  in red that it is waiting. If the network does not return, it stops with one message
  instead of dozens of errors.
- A file that is already at the destination is not overwritten without asking after an outage.
- While a folder reads slowly (a network share over Wi-Fi), the panel shows a spinning arc
  and "Reading…" with the path instead of leaving the previous folder's contents up.

## 1.1.9 – 2026-12-10

### cs
Prohlížeč F3 listuje fotkami a čte dokumenty

F3 na fotce teď listuje šipkami vlevo a vpravo všemi obrázky ve složce a po stranách ukazuje
náhled předchozího a dalšího. Umí i HEIC, WebP a AVIF a dokumenty Wordu, LibreOffice
a e-knihy otevře jako čitelný text – bez Office a bez dalších programů.

- Šipky vlevo a vpravo (i PgUp/PgDn, Home/End, klik na náhled) listují obrázky v pořadí
  panelu; po zavření stojí kurzor na posledním prohlíženém.
- Po stranách náhled předchozího a dalšího obrázku s klávesou, která tam vede.
- Fotky z iPhonu a dalších telefonů (HEIC), WebP a AVIF přes kodeky Windows; když kodek
  chybí, F3 řekne který a klávesa S otevře jeho stránku v Microsoft Store.
- DOCX, ODT, PPTX, ODP a EPUB se otevřou jako text s nadpisy, odrážkami a tabulkami,
  RTF s původním formátováním.
- EXE a DLL ukážou verzi, výrobce, 32/64 bit a podpis, certifikáty platnost a komu patří,
  písma vzorník, JSON a XML jsou odsazené. Klávesa D se k tomuto pohledu vrátí z textu
  nebo hexa.
- Obrovské soubory už prohlížeč nezaseknou: čte se na pozadí, Esc zavře okno kdykoli
  a obří fotky si berou zlomek paměti.

### en
The F3 viewer steps through photos and reads documents

F3 on a photo now steps through all pictures in the folder with the left and right arrows
and shows a preview of the previous and next one at the sides. It handles HEIC, WebP and
AVIF, and opens Word and LibreOffice documents and e-books as readable text – no Office
or other program needed.

- The left and right arrows (and PgUp/PgDn, Home/End, a click on a preview) step through
  the pictures in the panel's order; after closing, the cursor stands on the last one viewed.
- Previews of the previous and next picture at the sides, with the key that goes there.
- Photos from iPhones and other phones (HEIC), WebP and AVIF through the Windows codecs;
  when a codec is missing, F3 says which and S opens its Microsoft Store page.
- DOCX, ODT, PPTX, ODP and EPUB open as text with headings, bullets and tables, RTF with
  its own formatting.
- EXE and DLL show their version, maker, 32/64 bit and signature, certificates their
  validity and owner, fonts a sample sheet, JSON and XML come indented. D gets back to this
  view from text or hex.
- Huge files no longer freeze the viewer: reading runs in the background, Esc closes the
  window at any time and giant photos take a fraction of the memory.

## 1.1.8 – 2026-11-19

### cs
Přepnutí na správce a poctivá velikost složek

Složka, do které váš účet nesmí – třeba profil z jiné instalace Windows –
ukazovala velikost 0, i když v ní bylo 100 GB. Teď je u ní červený vykřičník a
tlačítko Switch to admin otevře program jako správce na stejných složkách.

- Velikost složky (Space, Alt+Shift+Enter) u složek, které nešly přečíst, ukáže
  červený vykřičník a stavový řádek řekne, že součet je menší, než je skutečnost.
- Tlačítko Switch to admin v horní liště otevře MHCommander jako správce
  se stejnými složkami, oknem i řazením; Windows se zeptají přes UAC.
- Okno spuštěné jako správce má v titulku „(Administrator)“.
- Run as administrator a Switch to admin spouštějí stejně jako „Spustit jako
  správce“ v Průzkumníku, takže Windows mohou ukázat svůj dotaz u staženého
  souboru místo hlášky o zásadě řízení aplikací; dotaz UAC patří k oknu
  MHCommanderu.

### en
Switch to admin, and folder sizes that tell the truth

A folder your account may not enter – another Windows installation's user
profile, say – showed a size of 0 even with 100 GB inside. Now it gets a red
exclamation mark, and the Switch to admin button reopens the program as
administrator on the same folders.

- Folder size (Space, Alt+Shift+Enter) marks folders that could not be read with
  a red exclamation mark, and the status line says the total is too small.
- The Switch to admin button in the top bar reopens MHCommander as administrator
  with the same folders, window and sorting; Windows asks through UAC.
- A window running as administrator says "(Administrator)" in its title.
- Run as administrator and Switch to admin start things exactly like Explorer's
  "Run as administrator", so Windows can show its own prompt for a downloaded
  file instead of a message about an application control policy; the UAC prompt
  belongs to the MHCommander window.

## 1.1.7 – 2026-11-18

### cs
Paralelní kopírování opravdu paralelně, řazení jako v Total Commanderu, spuštění jako správce

Volba Parallel v dialogu F5 se dosud ztrácela a soubory se kopírovaly po jednom – teď
jde vždy 8 souborů najednou, na síťovém disku několikrát rychleji. Seznam se řadí jako
v Total Commanderu a pravé tlačítko umí spustit program jako správce.

- F5 a F6 se zaškrtnutým Parallel kopírují 8 souborů najednou. Dřív se volba
  z dialogu ztratila a vše šlo po jednom, stejně tak Ctrl+V a přetažení myší.
  Na síťovém disku je kopírování tisíců malých souborů několikrát rychlejší.
- Počet souběžných souborů už nezávisí na počtu jader procesoru – vždy 8.
- Řazení podle jazyka Windows jako v Total Commanderu: `_` a ostatní znaky
  na začátku, před číslicemi a písmeny; `č` za `c`, `ch` za `h`.
- Pravé tlačítko → Run as administrator spustí program nebo skript pod kurzorem
  jako správce (Windows se zeptají přes UAC).

### en
Parallel copy that really is parallel, Total Commander sort order, run as administrator

The Parallel option of the F5 dialog used to get lost and files went across one at
a time – now 8 files go at once, several times faster on a network drive. The list
sorts the way Total Commander does, and the right-click menu can start a program as
administrator.

- F5 and F6 with Parallel ticked copy 8 files at once. Before, the choice was lost
  on the way from the dialog and everything went one by one – Ctrl+V and drag and
  drop as well. Thousands of small files reach a network drive several times faster.
- The number of files in flight no longer depends on the processor's cores – always 8.
- Names sort by the Windows language, as in Total Commander: `_` and other symbols
  first, before digits and letters; accented letters next to their base letter.
- Right-click → Run as administrator starts the program or script under the cursor
  elevated (Windows asks through UAC).

## 1.1.6 – 2026-11-15

### cs
ZIP v panelu, obrázky v F3, hledání textu a hromadné přejmenování

Enter na ZIP souboru ukáže jeho obsah v panelu jako složku, stejně jako v Total
Commanderu – už se neotvírá Průzkumník. Zástupce složky vede do složky, F3 ukáže
fotku jako obrázek, Alt+F7 najde text uvnitř souborů a Ctrl+M přejmenuje víc souborů
najednou podle vzoru.

- Enter na zástupci (`.lnk`) složky otevře tu složku v panelu místo okna Průzkumníka;
  zástupce programu se spustí jako dřív.
- F3 na obrázku (JPG, PNG, GIF, BMP, TIFF, ICO) ukáže obrázek zmenšený do okna
  a otočený podle fotoaparátu; H přepne na hex, I zpátky na obrázek.
- Alt+F7 má pole „Containing text“: najde soubory s daným textem v UTF-8, UTF-16
  i ve starém kódování Windows-1250, volitelně s rozlišením velkých a malých písmen.
- Ctrl+M (nebo Multi-rename v menu) přejmenuje označené soubory podle vzoru:
  `[N]` jméno, `[C]` čítač, `[YMD]` datum, hledat a nahradit, velká a malá písmena.
  Nová jména jsou vidět předem a kolize se ukážou červeně, než se cokoli změní.

- Enter (nebo Ctrl+PgDn) na `.zip` vejde do archivu, Backspace z něj vyjde zpátky
  na archiv. Procházet jde i podsložky.
- F3, F4 a Enter na souboru v archivu ho otevřou z rozbalené kopie.
- F5 rozbalí označené soubory a složky do druhého panelu, i se strukturou a původními
  daty; na soubory, které v cíli už jsou, se zeptá jednou pro všechny.
- Space a Alt+Shift+Enter sečtou velikost složky v archivu, nic se nerozbaluje.
- Archiv je jen pro čtení – mazání, přesun, přejmenování ani kopírování dovnitř
  nejdou, stavový řádek řekne proč.
- Správná diakritika i v ZIPech z Průzkumníku a starších programů.
- Řazení podle velikosti (Ctrl+F5) řadí složky podle velikosti spočítané přes
  Alt+Shift+Enter nebo Space; seznam se přeřadí, jakmile výpočet doběhne.

### en
ZIP in the panel, pictures in F3, text search and multi-rename

Enter on a ZIP file shows its contents in the panel like a folder, as in Total
Commander – no more File Explorer. A shortcut to a folder leads to the folder, F3
shows a photo as a picture, Alt+F7 finds text inside files and Ctrl+M renames many
files at once by a pattern.

- Enter on a shortcut (`.lnk`) to a folder opens that folder in the panel instead
  of a File Explorer window; a shortcut to a program runs as before.
- F3 on a picture (JPG, PNG, GIF, BMP, TIFF, ICO) shows it shrunk to the window and
  turned the way the camera meant; H switches to hex, I back to the picture.
- Alt+F7 has a "Containing text" box: it finds files holding the text in UTF-8,
  UTF-16 and the old Windows-1250 encoding, optionally matching case.
- Ctrl+M (or Multi-rename in the menu) renames the marked files by a pattern:
  `[N]` name, `[C]` counter, `[YMD]` date, search and replace, upper and lower case.
  The new names show beforehand and clashes are red before anything changes.

- Enter (or Ctrl+PgDn) on a `.zip` goes into the archive, Backspace leaves it back
  onto the archive. Subfolders can be browsed too.
- F3, F4 and Enter on a file in the archive open it from an unpacked copy.
- F5 unpacks the marked files and folders into the other panel, keeping the structure
  and the original dates; files already there are asked about once for all of them.
- Space and Alt+Shift+Enter add up a folder in the archive without unpacking anything.
- The archive is read only – delete, move, rename and copying into it are refused,
  the status line says why.
- Correct accented names also in ZIPs made by File Explorer and older programs.
- Sorting by size (Ctrl+F5) orders folders by the size worked out with
  Alt+Shift+Enter or Space; the list resorts as soon as the count is done.

## 1.1.5 – 2026-11-12

### cs
Porovnání složek a rychlejší telefon

Shift+F2 porovná oba panely a označí, co na druhé straně chybí – F5 pak dokopíruje
jen to. Složka v telefonu se načítá výrazně rychleji.

- Shift+F2 (nebo položka Compare folders v menu na pravém tlačítku) označí v každém
  panelu soubory a složky, které druhý panel nemá, a soubory, které jsou novější.
  F5 pak zkopíruje jen označené.
- Porovnání pracuje s tím, co panely už načetly – telefon se nečte znovu.
- Proti telefonu se porovnává jen velikost: telefon dává zkopírovanému souboru datum
  kopírování, takže stejné fotky dřív vypadaly jako novější.
- Prázdný soubor (pozůstatek nepovedeného kopírování) se nikdy nenabídne ke zkopírování
  přes soubor s daty.
- Výpis složky v telefonu se čte stejně rychle jako v Průzkumníku, i u tisíců fotek.

### en
Folder compare and a faster phone

Shift+F2 compares the two panels and marks what the other side lacks – F5 then copies
just that. A phone folder lists much faster.

- Shift+F2 (or Compare folders in the right-click menu) marks in each panel the files
  and folders the other panel does not have, and the files that are newer. F5 then
  copies only the marked ones.
- The compare works on what the panels already hold – a phone is not read again.
- Against a phone only the size counts: a phone dates a copied file by the copy, so
  identical photos used to look newer.
- An empty file (left by a failed copy) is never offered over a file with data.
- A phone folder now lists as fast as in File Explorer, even with thousands of photos.

## 1.1.4 – 2026-11-02

### cs
Řazení bez nového čtení

Změna řazení už složku nečte znovu, jen přeuspořádá položky, které už má panel načtené. Na telefonu, kde
čtení velké složky trvá minuty, je to rozdíl mezi minutou a okamžikem.

- Ctrl+F3 až Ctrl+F6 a klik na hlavičku sloupce přeřadí seznam okamžitě, bez
  nového čtení složky – rychle i u tisíců fotek z telefonu nebo na pomalém síťovém disku.
- Kurzor zůstane na stejném souboru a označené soubory zůstanou označené.
- Změna řazení během čtení složky z telefonu platí i pro položky, které teprve dorazí.
- Složku znovu načte F9 (Refresh), když je potřeba.

### en
Sorting without reading again

Changing the sort order no longer reads the folder again, it just re-sorts what the
panel already holds. On a phone, where reading a big folder takes minutes, that is the
difference between a minute and an instant.

- Ctrl+F3 to Ctrl+F6 and a click on a column header re-sort the list at once, with no
  new read of the folder – fast even with thousands of photos on a phone or on a slow share.
- The cursor stays on the same file and marked files stay marked.
- A change of order while a phone folder is still being read also applies to the items
  still to come.
- F9 (Refresh) reads the folder again when needed.

## 1.1.3 – 2026-10-31

### cs
Telefon na kabelu

Telefon, tablet nebo fotoaparát připojený kabelem (MTP) se objeví v nabídce disků
a dá se procházet a kopírovat z něj i do něj, i když ho Windows nepřipojí jako disk.

- Zařízení připojené kabelem je v nabídce disků za disky jako `[device]`; panel ho
  prochází jako složky `mtp:\Telefon\Internal storage\…`, se jmény jako v Průzkumníku.
- F5 a F6 kopírují a přesouvají oběma směry, F7 založí složku a F8 maže přímo
  na zařízení; průběh a konflikty ukazuje dialog Windows, okno zůstává použitelné.
- Mazání na zařízení je bez koše, dotaz na to upozorní.
- Enter, F3 a F4 na souboru z telefonu ho stáhnou do dočasné složky a otevřou kopii
  (u velkého videa je vidět průběh).
- Co na zařízení nejde (přejmenování, schránka, konzole, příkazový řádek), hlásí
  stavový řádek a radí soubor nejdřív zkopírovat na disk.
- Velká složka (tisíce fotek) se ukazuje průběžně: první stránka hned, dole v info
  řádku běží „Reading... N files found“, opuštění složky čtení zastaví.
- Po kopírování, mazání nebo nové složce se telefon znovu nečte: panel se upraví na
  místě a čtení, které zrovna běží, pokračuje.
- Odpojený telefon zmizí z nabídky a panel, který na něm stál, přejde na
  systémový disk.
- Nápověda F1 doplněna o telefon na kabelu a Shift+F4.

### en
Phone on a cable

A phone, tablet or camera on a USB cable (MTP) appears in the drive list and can be
browsed and copied to and from, even though Windows does not mount it as a drive.

- A device on a cable is listed after the drives as `[device]`; the panel browses it
  as folders `mtp:\Phone\Internal storage\…`, with the names Explorer shows.
- F5 and F6 copy and move both ways, F7 creates a folder and F8 deletes right on
  the device; progress and conflicts use the Windows dialog, the window stays usable.
- Deleting on the device has no recycle bin; the prompt says so.
- Enter, F3 and F4 on a file of the phone fetch it to a temporary folder and open the
  copy (a big video shows its progress).
- What the device cannot do (renaming, clipboard, console, command line) is reported
  in the status line with the advice to copy the file to a disk first.
- A big folder (thousands of photos) shows as it arrives: the first page at once,
  "Reading... N files found" running in the info line, leaving the folder stops the read.
- After a copy, a delete or a new folder the phone is not read again: the panel is
  updated in place and a read that is under way carries on.
- An unplugged phone leaves the list and a panel that was on it moves to the
  system drive.
- F1 help now covers the phone on a cable and Shift+F4.

## 1.1.2 – 2026-10-15

### cs
Opravy chyb a optimalizace

Opraveno několik chyb při kopírování, přesunu, balení a mazání a okno už nezamrzá
na nedostupném síťovém disku.

- Kopírování, přesun a balení jsou bezpečnější v neobvyklých situacích, například
  u položek se stejným jménem, odkazů na složky nebo skrytých souborů v cíli.
- Mazání do koše se zeptá, když se soubor do koše nevejde a smazal by se natrvalo.
- Okno nezamrzne kvůli nedostupnému síťovému disku při startu, při připojení
  zařízení ani při zakládání složek a souborů.
- Opravy přejmenování (Shift+F6, změna velikosti písmen), příkazu `cd` a cest
  s lomítkem na konci.
- Cíl kopírování, přesunu i balení s lomítkem na konci (`D:\nova\`) je vždy složka
  — vytvoří se a položka jde dovnitř; dřív z toho u jedné položky vznikl soubor
  toho jména.
- Hlášky „Created …“ a „Renamed …“ po F7 a Shift+F6 zůstávají ve stavovém řádku;
  dřív zmizely hned, jak panel dočetl.
- Sloupec Size unese přesnou velikost souboru až do 1 TB; nad 10 GB se dřív ořízla.
- Přesun na stejném disku se ptá na přepsání jen jednou, i když cílový soubor
  je zrovna otevřený jinde.
- Ctrl+E ukáže historii příkazového řádku jako menu, 1–9 vloží příkaz do řádku.
- Opraveno rychlé hledání Alt+písmeno v seznamu.

### en
Bug fixes and optimisations

Several bugs in copying, moving, packing and deleting are fixed, and the window no
longer freezes on a network drive that does not answer.

- Copying, moving and packing are safer in unusual cases, such as items with the same
  name, links to folders or hidden files at the destination.
- Deleting to the recycle bin asks first when a file does not fit in the bin and would
  be deleted for good.
- The window no longer freezes on an unreachable network drive at start, when a
  device is plugged in, or when creating folders and files.
- Fixes to renaming (Shift+F6, change of letter case), the `cd` command and paths
  ending in a backslash.
- A copy, move or pack destination ending in a backslash (`D:\new\`) is always a
  folder - it is created and the item goes inside; for a single item it used to
  become a file of that name.
- The "Created ..." and "Renamed ..." messages after F7 and Shift+F6 stay in the
  status line; they used to vanish as soon as the panel had reread itself.
- The Size column holds an exact file size up to 1 TB; above 10 GB it was cut off.
- A move on the same disk asks about overwriting only once, even when the file at
  the destination is open elsewhere.
- Ctrl+E shows the command line history as a menu; 1-9 puts a command back on the line.
- Fixed the Alt+letter quick search in the list.

## 1.1.1 – 2026-10-15

### cs
Počítač neusne uprostřed kopírování

Dokud MHCommander kopíruje, přesouvá, balí nebo maže, Windows nepřejdou do režimu
spánku. Po probuzení se disk nebo síť nemusely probrat a rozjeté kopírování zamrzlo.

- Během kopírování, přesunu, balení do ZIPu a mazání počítač z nečinnosti neusne;
  obrazovka zhasnout smí. Zavřené víko nebo ruční uspání to nepřebije.
- Zrušené kopírování už nehlásí rozdělaný soubor jako zkopírovaný.

### en
The computer stays awake in the middle of a copy

While MHCommander copies, moves, packs or deletes, Windows does not go to sleep. After
waking up, a disk or a share might not come back and the running copy froze.

- During a copy, move, ZIP pack or delete the computer does not fall asleep when left
  alone; the screen may still turn off. A closed lid or Sleep chosen by hand still wins.
- A cancelled copy no longer counts the half-copied file as copied.

## 1.1.0 – 2026-10-15

### cs
Balení do ZIPu a cesty delší než 260 znaků

Alt+F5 zabalí označené soubory a složky do ZIPu. Složky hlouběji než 260 znaků se dají
otevřít, prohlížet i kopírovat.

- Alt+F5 zabalí označené do ZIPu, ve výchozím stavu do druhého panelu a pod jménem
  položky; F2 v dialogu balí na pozadí. Najdete to i v kontextovém menu.
- Fotky, videa a archivy se do ZIPu jen uloží, znovu se nekomprimují — balení je rychlejší.
- Zrušené nebo nepovedené balení nenechá rozbitý archiv a přepisovaný archiv zůstane
  netknutý.
- Složky hlouběji než 260 znaků se dají otevřít, prohlížet (F3), změřit (Space)
  i kopírovat a přesouvat (F5, F6) — dřív se jejich obsah nenačetl.

### en
Pack to ZIP and paths longer than 260 characters

Alt+F5 packs the marked files and folders into a ZIP. Folders deeper than 260 characters
can be opened, viewed and copied.

- Alt+F5 packs what is marked into a ZIP, by default into the other panel and named
  after the item; F2 in the dialog packs in the background. It is in the context menu too.
- Photos, videos and archives are stored in the ZIP as they are, not compressed again —
  packing is faster.
- A cancelled or failed pack leaves no broken archive behind, and an archive being
  replaced stays untouched.
- Folders deeper than 260 characters can be opened, viewed (F3), measured (Space) and
  copied or moved (F5, F6) — their contents used to fail to load.

## 1.0.9 – 2026-10-15

### cs
Okno nezamrzne kvůli uspanému disku

Hned po spuštění okno reaguje a vykreslí se celé, i když síťový disk nebo mechanika
teprve probouzí.

- Jmenovky disků v rozbalovacím seznamu se zjišťují na pozadí — dřív čekalo celé okno
  několik sekund, než odpověděl uspaný síťový disk nebo mechanika.
- Okno se na obrazovce objeví až hotové, včetně obsahu obou panelů — není vidět, jak se
  jednotlivé prvky postupně kreslí.

### en
No more freeze on a sleeping drive

The window responds and draws in full right after start, even while a network drive or
an optical drive is still waking up.

- The window shows up only once it is complete, the contents of both panels included —
  no more watching it being drawn piece by piece.
- Drive labels in the drive list are read in the background — the whole window used to
  wait several seconds for a sleeping network drive or optical drive to answer.

## 1.0.8 – 2026-10-13

### cs
Rychlé otevření složky s mnoha programy

Složka plná instalátorů (typicky Stažené soubory) se otevře hned, ne až po několika
sekundách.

- Vlastní ikony programů (.exe), zástupců a souborů .ico se načítají na pozadí — seznam
  se ukáže okamžitě s ikonou typu a skutečné ikony doskočí za chvíli.

### en
Folders full of programs open fast

A folder full of installers (Downloads, typically) opens at once instead of after
several seconds.

- The icons of programs (.exe), shortcuts and .ico files load in the background — the
  list shows at once with the icon of the type, and the real icons follow a moment later.

## 1.0.7 – 2026-09-30

### cs
Mazání a kopírování na pozadí, historie složek

Mazání i kopírování jde rovnou na pozadí s viditelným průběhem, na síťovém disku se
maže rychle paralelně. Přibyla historie složek a Shift+F4 pro nový soubor.

- F2 v dotazu na kopírování i mazání spustí akci na pozadí; průběh s pruhem je ve
  stavovém řádku, kliknutím se dá zastavit nebo otevřít přehled úloh.
- Mazání na síťovém disku maže 8 souborů najednou; dotaz varuje, že na síti a flashce
  není koš.
- Alt+← / Alt+→ zpět a vpřed po složkách, Alt+↓ posledních 20 složek.
- Shift+F4 vytvoří nový soubor a otevře ho v editoru.
- Enter v dotazu na smazání do koše potvrdí; dokončená úloha se ohlásí ve stavovém řádku.

### en
Delete and copy in the background, folder history

Delete and copy can go straight to the background with visible progress, and a network
drive is cleared quickly in parallel. New: folder history and Shift+F4 for a new file.

- F2 in the copy or delete question runs it in the background; progress and a bar show
  in the status line, a click stops it or opens the list of jobs.
- A delete on a network drive removes 8 files at once; the question warns that a share
  or a stick has no recycle bin.
- Alt+← / Alt+→ go back and forward through folders, Alt+↓ lists the last 20.
- Shift+F4 creates a new file and opens it in its editor.
- Enter confirms a delete to the recycle bin; a finished job is announced in the status line.

## 1.0.6 – 2026-09-30

### cs
Modernější vzhled a editor podle typu souboru

Tmavý režim je tmavý až do titulku okna, aktivní panel má kolem sebe modrou záři
a tlačítka jsou menší a zaoblená. F4 umí pro každý typ souboru jiný editor, třeba
textové soubory v UltraEditu.

- Editor podle typu souboru: pravé tlačítko → „Editors for F4…“. Pravidla „maska →
  program“, například `*.txt *.htm` → UltraEdit, ostatní soubory ve výchozím editoru
  (Notepad). Dialog ukáže, čím se otevře soubor pod kurzorem, a Add… rovnou nabídne
  jeho příponu i nainstalovaný editor.
- Tmavý titulek okna i všech dialogů, na Windows 11 zaoblené rohy a tenký modrý
  okraj okna.
- Kolem aktivního panelu jemná modrá záře, řádek s kurzorem má vlevo modrý proužek.
- Menší zaoblená tlačítka, pod myší zvýrazněná; na liště F1–F10 je klávesa modře.
  Tlačítko, které potvrdí Enter, má modrý okraj.
- V tmavém režimu jsou tmavá i zaškrtávátka, výběr disku a ukazatele průběhu
  kopírování (tenké modré místo zelených).
- Oprava: dialog pro novou složku měl v tmavém režimu bílé pole a světlá tlačítka.

### en
A more modern look and an editor per file type

Dark mode is dark right up to the title bar, the active panel has a soft blue glow
and the buttons are smaller and rounded. F4 can open each file type in its own
editor, text files in UltraEdit for example.

- Editor per file type: right-click → "Editors for F4…". Rules "mask → program",
  e.g. `*.txt *.htm` → UltraEdit, everything else in the default editor (Notepad).
  The dialog shows what the file under the cursor opens in, and Add… offers its
  extension and an installed editor straight away.
- Dark title bar on the window and every dialog; on Windows 11 round corners and a
  thin blue window border.
- A soft blue glow round the active panel, and a blue stripe on the left of the
  cursor row.
- Smaller rounded buttons that light up under the mouse; the F1–F10 bar shows the key
  in blue. The button Enter presses has a blue edge.
- In dark mode the check boxes, the drive list and the copy progress bars are dark
  too (thin blue bars instead of green ones).
- Fix: the new folder dialog had a white text box and light buttons in dark mode.

## 1.0.5 – 2026-09-30

### cs
Kopírování na pozadí a psaní rovnou do příkazového řádku

Kopírování jde poslat na pozadí a dál pracovat, panely se během kopírování průběžně
plní a psaní v seznamu jde rovnou do příkazového řádku jako v Total Commanderu.

- Kopírování a přesun na pozadí: tlačítko Background v okně průběhu okno schová
  a kopírování běží dál. Průběh je vidět vpravo ve stavovém řádku, kliknutím se okno
  vrátí. Dotaz na přepsání souboru okno vytáhne samo; zavření programu během
  kopírování se zeptá a kopírování nejdřív zastaví.
- Panely se během kopírování průběžně obnovují, takže nové soubory a složky přibývají
  na očích. Označení a spočítané velikosti složek obnovení přežijí.
- Oprava: po kopírování na síťový disk se nový obsah někdy neukázal, dokud se panel
  neobnovil ručně – Windows drží výpis sdílené složky v mezipaměti až 10 sekund.
  Cílový panel se teď po kopírování obnoví ještě jednou, až mezipaměť vyprší.
- Psaní v seznamu jde rovnou do příkazového řádku – stačí napsat `cd ..` a Enter,
  bez klikání do řádku.
- Skok na soubor podle počátečních písmen je nově na Alt+písmena (dřív samotná
  písmena, ta teď patří příkazovému řádku).

### en
Background copying and typing straight into the command line

Copies can go to the background while you keep working, the panels fill up while
a copy runs, and typing on the list goes straight to the command line, the way
Total Commander does it.

- Copy and move in the background: the Background button in the progress window
  hides it and the copy carries on. Its progress shows on the right of the status
  line, and a click brings the window back. A question about overwriting a file
  brings it back by itself; quitting during a copy asks first and stops the copy.
- The panels refresh while a copy runs, so new files and folders appear as they
  arrive. Marks and worked-out folder sizes survive the refresh.
- Fix: after copying to a network drive the new content sometimes did not show until
  the panel was refreshed by hand – Windows keeps a share's folder listing cached for
  up to 10 seconds. The target panel now refreshes once more after that runs out.
- Typing on the file list goes straight to the command line – just type `cd ..`
  and Enter, no click into the line first.
- Jumping to a file by its first letters is now Alt+letters (plain letters belong
  to the command line now).

## 1.0.4 – 2026-09-29

### cs
Oblíbené složky, nabídka Start a tmavé posuvníky

Ctrl+D otevře oblíbené složky – skok klávesou 1–9, přidání aktuální složky a úprava
seznamu. Aplikaci jde přidat do nabídky Start, posuvníky v tmavém režimu jsou tmavé
a zmizel zbytečný vodorovný posuvník.

- Oblíbené složky Ctrl+D: menu pod lištou cesty, klávesy 1–9 skočí přímo na složku,
  „Add current folder…“ přidá aktuální složku, „Edit favorites…“ seznam upraví
  (přidat, upravit, smazat, změnit pořadí). Ukládá se do `MHCommander.ini`.
- Přidání do nabídky Start: při prvním spuštění nabídka, kdykoli později v kontextovém
  menu „Add to Start menu“. Z nabídky Start nebo z ikony na hlavním panelu se pak dá
  aplikace připnout na hlavní panel.
- Tmavý režim má tmavé posuvníky a přepínač je přebarví za běhu.
- Zmizel vodorovný posuvník, který se ukazoval, i když se sloupce vešly; v úzkém okně,
  kde se nevejdou, zůstává.
- Prázdná DVD mechanika nebo čtečka karet hlásí „not ready – no disc or card inserted“
  a v seznamu disků je vidět jako `[no disc]`; seznam disků se po neúspěšném přepnutí
  vrátí na disk, na kterém panel opravdu je.
- Výsledek mazání, kopírování a příkazů zůstane ve stavovém řádku – dřív ho hned
  přepsalo znovunačtení panelů, takže nebylo vidět, jak operace dopadla.
- Po neúspěšném přepnutí složky zůstane v panelu řádek s počty souborů.

### en
Favourite folders, Start menu and dark scrollbars

Ctrl+D opens favourite folders – jump with 1–9, add the current folder and edit the
list. The app can add itself to the Start menu, scrollbars are dark in dark mode and
the needless horizontal scrollbar is gone.

- Favourite folders on Ctrl+D: a menu under the path bar, keys 1–9 jump straight to a
  folder, "Add current folder…" adds the one you are in, "Edit favorites…" edits the
  list (add, edit, delete, reorder). Stored in `MHCommander.ini`.
- Add to the Start menu: offered on the first start, any time later from the context
  menu ("Add to Start menu"). From there, or from the taskbar icon, the app pins to the
  taskbar in one click.
- Dark mode has dark scrollbars, and the mode switch recolours them on the fly.
- The horizontal scrollbar no longer shows when the columns fit; in a narrow window
  where they do not, it stays.
- An empty DVD drive or card reader says "not ready – no disc or card inserted" and
  shows as `[no disc]` in the drive list; after a failed switch the drive list goes back
  to the drive the panel is really on.
- The result of a delete, copy or command stays in the status line – a panel reload
  used to wipe it at once, so you could not see how it went.
- After a failed folder change the panel keeps its file count line.

## 1.0.3 – 2026-09-15

### cs
Volby přežijí restart, filtr, příkazový řádek a schránka

Nastavení se ukládá do `MHCommander.ini`, přibyl filtr seznamu (Ctrl+S), příkazový
řádek pod panely, schránka a drag & drop kompatibilní s Explorerem, přejmenování
v seznamu, velikosti adresářů a prohlížeč s detekcí kódování a hledáním.

- Volby přežijí restart: `MHCommander.ini` vedle exe (režim, skryté soubory,
  Parallel, okno, splitter, cesty a řazení panelů, `Editor=` pro F4, historie
  příkazů). Když složka není zapisovatelná, jde do `%APPDATA%\MHSW.NET`.
- Filtr seznamu Ctrl+S (`*.cs`, `report*`, část jména, víc masek mezerou).
- Příkazový řádek pod panely: `cd`, `cd ..`, `X:` řeší panel, ostatní `cmd /c`;
  Ctrl+Enter / Ctrl+Shift+Enter vloží jméno / cestu; historie Up/Down.
- Prohlížeč F3: detekce kódování (BOM, UTF-8, UTF-16, Windows-1250), Ctrl+F hledání,
  F3 / Shift+F3 další / předchozí, W zalamování, A / H text / hex.
- Shift+F6 přejmenování v seznamu, Alt+Enter vlastnosti, Ctrl+PgUp / PgDn,
  Ctrl+F3–F6 řazení se šipkou v hlavičce, Ctrl+A, Numpad + / −, Shift+šipky,
  Ctrl+T konzole v aktuální složce, kontextové menu (pravé tlačítko, Shift+F10).
- Schránka Ctrl+C / X / V ve formátu Exploreru, Ctrl+Shift+C cesty jako text,
  drag & drop mezi panely i z Exploreru.
- Space na adresáři spočítá jeho velikost (Alt+Shift+Enter všechny), F5 / F6
  před startem zkontrolují volné místo v cíli. Velikost naskakuje průběžně a vedle
  ní se točí kolečko, dokud výpočet běží; od 1 MB se ukazuje zkráceně (MB, GB).
- Hledání souborů Alt+F7: maska (`*.cs`, víc masek mezerou), složka, podsložky,
  velikost od–do (B/kB/MB/GB) a datum od–do. Výsledky přibývají za běhu, Esc hledání
  zastaví, Enter na nálezu na něj postaví kurzor v panelu. Zvládne i `*.*` přes
  celý systémový disk bez zamrznutí.
- Nápověda F1 ve dvou sloupcích.
- Tlačítko Path... zrušeno (duplicita ke kliknutí na lištu cesty a Ctrl+P), lišta
  cesty má tooltip. Swap panels a Same folder hlásí, když panely už ukazují totéž.
- Oprava: panel si nepamatoval svou cestu, takže Refresh, Up, Swap a Same folder
  pracovaly s prázdnou cestou.

### en
Settings that survive a restart, a filter, a command line and the clipboard

Settings are kept in `MHCommander.ini`; new are a list filter (Ctrl+S), a command
line under the panels, Explorer-compatible clipboard and drag & drop, rename in
place, folder sizes, and a viewer with encoding detection and search.

- Settings survive a restart: `MHCommander.ini` next to the exe (theme, hidden
  files, Parallel, window, splitter, panel paths and sorting, `Editor=` for F4,
  command history). Falls back to `%APPDATA%\MHSW.NET` when the folder is read-only.
- List filter Ctrl+S (`*.cs`, `report*`, part of a name, several masks with a space).
- Command line under the panels: `cd`, `cd ..` and `X:` move the panel, anything
  else runs through `cmd /c`; Ctrl+Enter / Ctrl+Shift+Enter insert the name / path;
  Up/Down history.
- Viewer F3: encoding detection (BOM, UTF-8, UTF-16, Windows-1250), Ctrl+F find,
  F3 / Shift+F3 next / previous, W wrap, A / H text / hex.
- Shift+F6 rename in place, Alt+Enter properties, Ctrl+PgUp / PgDn, Ctrl+F3–F6
  sorting with an arrow in the header, Ctrl+A, Numpad + / −, Shift+arrows, Ctrl+T
  console in the current folder, context menu (right button, Shift+F10).
- Clipboard Ctrl+C / X / V in Explorer's format, Ctrl+Shift+C paths as text,
  drag & drop between the panels and from Explorer.
- Space on a folder computes its size (Alt+Shift+Enter for all of them); F5 / F6
  check the free space at the destination before they start. The size grows as
  the folder is walked, with a spinner next to it; from 1 MB up it is abbreviated
  (MB, GB).
- Find files Alt+F7: mask (`*.cs`, several with a space), folder, subfolders, size
  from–to (B/kB/MB/GB) and date from–to. Hits appear while the search runs, Esc
  stops it, Enter on a hit puts the panel's cursor on it. Copes with `*.*` across
  a whole system drive without freezing.
- F1 help in two columns.
- The Path... button is gone (it duplicated a click on the path bar and Ctrl+P); the
  path bar has a tooltip. Swap panels and Same folder say so when both panels
  already show the same folder.
- Fix: a panel did not remember its own path, so Refresh, Up, Swap and Same folder
  worked with an empty one.

## 1.0.2 a starší

- Dva panely, F3–F8, UNC cesty, tmavý a světlý režim, paralelní kopírování,
  přesun přejmenováním na stejném svazku. (Změny mezi 1.0.1 a 1.0.2 nebyly
  zapsané; changelog začíná verzí 1.0.3.)
