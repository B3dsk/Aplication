# Desktop DEV – VCK-METROLOGY CENTER
Webový modul je pozastavený. Aktívna verzia je natívna Windows Forms aplikácia.

## Prenosný balík pre Windows x64

Vyberte [DEV](https://github.com/B3dsk/Aplication/releases/download/desktop-dev/VCK-MC-DEV.zip) alebo [DEMO](https://github.com/B3dsk/Aplication/releases/download/desktop-dev/VCK-MC-DEMO.zip). Každý ZIP rozbaľte do vlastného prázdneho priečinka. Spustite **VCK-MC/VCK-MC.exe**. Vedľa neho musí zostať priečinok **Source** so všetkými knižnicami.

DEV obsahuje aj voliteľný server v Source/DEV-Server a aktualizačný skript v Source/Tools. Balíky s koncovkou win-x64 sú pre staršie spúšťače.

V DEMO použite meno a heslo `admin`. V časti Meradlá môžete pridávať, upravovať a mazať fiktívne údaje. Obnoviť DEMO alebo nové spustenie vráti pôvodných 25 meradiel. Tri historické PDF ostávajú nezmenené aj po úprave údajov. Nájdete ich v Certifikátoch a v Source/Certificates. Demo neotvára pracovnú databázu.

Pri aktualizácii nerozbaľujte ZIP cez starý balík, inak v ňom zostanú pôvodné súbory. Umiestnenie používateľských údajov sa nemení.

## Spúšťač iba na vývoj

- **1 alebo Enter** spustí iba aplikáciu. Pri prvom použití importujte anonymizované testovacie údaje.
- **2** spustí aplikáciu a samostatné okno servera. Po ukončení aplikácie sa ukončí aj server spustený touto voľbou.
- **3** spustí iba server. Ukončíte ho cez Ctrl+C.
- **0** ukončí spúšťač bez sťahovania.

Pred zapnutím servera skontrolujte cestu k databáze a potvrďte `DEV`. Klávesom Q ho zrušíte. Server číta údaje aj prílohy cez nešifrované HTTP na súkromnej adrese, port 8765. Pre mobil použite zobrazenú adresu a dočasný PIN. Nepoužívajte ostré dáta ani presmerovanie portov. Ak staršia offline kópia server neobsahuje, zvoľte 1 alebo sa pripojte na internet pre aktualizáciu.


Nový spúšťač uprednostňuje `VCK-METROLOGY CENTER.exe`. Pre staršie overené vydania podporuje aj `CCK-MC.exe`. Aktualizovaný spúšťač treba jednorazovo nahradiť. Verzie ukladá do `%LOCALAPPDATA%\VCK-METROLOGY CENTER\versions` ako `VCK-METROLOGY-CENTER-win-x64.zip`. Samostatný server používa podpriečinok `dev-server\versions`. Starší overený archív môže skopírovať aj offline. Názov balíka na GitHube ostáva kvôli kompatibilite pôvodný. Účty a údaje zostávajú v `%LOCALAPPDATA%\CCK-MC\data`, preto pôvodný priečinok nemažte. Staršie spúšťače používajú kompatibilnú kópiu EXE v balíku.

`Spustit_VCK-METROLOGY CENTER_DEV.cmd` je jediný štartovací súbor. Nevyžaduje kompiláciu, Visual Studio, .NET SDK ani administrátorské práva. Pri každom spustení skontroluje verejný vývojový prerelease desktop-dev, stiahne hotový Windows x64 ZIP len pri zmene SHA-256, overí digest a spustí EXE. Pri nedostupnom GitHube použije posledný overený lokálny archív. Prvý štart vyžaduje internet. Zdrojový kód sa na klientovi nezostavuje.

GitHub Actions pri úspešnej kompilácii a syntetickom self-teste najnovšieho main aktualizuje rovnaký vývojový kanál. Neúspešná kompilácia alebo testy nepublikujú nový balík. Release poznámky obsahujú skutočný commit zostavenia; desktop-dev je pevný názov distribučného kanála, nie nemenné vydanie. Pri výmene assetu môže byť krátko nedostupný; launcher použije cache. SHA-256 z GitHubu overuje integritu, nie nezávislý podpis vydavateľa.

## Testovanie
Pilot umožňuje import do novej lokálnej databázy, prezeranie, hľadanie a ručné vytvorenie/otvorenie Excelu. Údaje sú oddelené od aplikácie v %LOCALAPPDATA%/CCK-MC/data. Ide o jednoužívateľský vývojový režim bez autentifikácie; iba anonymizované testovacie dáta. Nepoužívať na produkciu ani na sieťovom zdieľaní. Úpravy, automatická synchronizácia po úprave, účty, oprávnenia a zvyšné R-01 až R-29 sú predmetom ďalšieho vývoja. Pred produkčným použitím validácia a bezpečnostné posúdenie.

## Aktualizácie od verzie 0.1
Spúšťač kontroluje kanál desktop-dev pri každom štarte. V Nastaveniach vyberte „Skontrolovať aktualizácie“. Porovnáva sa poradové číslo zostavenia GitHub Actions, takže novšia zostava môže mať rovnakú verziu. Po potvrdení reštartu spúšťač zopakuje kontrolu, overí SHA-256 a otvorí aplikáciu v pôvodnom režime. Pri režime 2 treba opäť potvrdiť spustenie servera. Pri nedostupnom GitHube sa môže spustiť posledná overená lokálna kópia. Staršie spúšťače vyžadujú ručné opätovné spustenie.

## Výmena nových meradiel medzi pracoviskami v DEV

Na každom počítači nastavte lokálnu evidenciu a rovnaký dôveryhodný spoločný priečinok. Počas behu aplikácie sa ďalšia kontrola spustí 15 sekúnd po dokončení predchádzajúceho cyklu. Základná výmena prijíma len nové meradlá. Rozšírenú výmenu možno zapnúť podľa postupu nižšie. Zmazania sa neprenášajú.

- Administrátor a dielňa odosielajú vlastné nové meradlá a prijímajú nové meradlá z ostatných pracovísk.
- Oddelenie prijíma do lokálnej databázy iba meradlá s názvom svojho oddelenia. Neodosiela súbory a nespúšťa export Excelu, import certifikátov ani zálohovanie.
- Manažér kvality sa výmeny nezúčastňuje.

Prijaté záznamy majú v audite operáciu `sync-create`. Pri rozdielnych údajoch s rovnakým ID skontrolujte pôvodné evidencie. Aplikácia existujúce meradlo neprepíše. Ak sú pri prvom prijatí dve rôzne verzie, vynechá obe a oznámi konflikt.

Súbory v `Sync/InstrumentCreates-v1` obsahujú čitateľné údaje všetkých oddelení. Filter aplikácie neobmedzuje priamy prístup cez súborový systém. Používajte iba anonymizované údaje. Kontrolný súčet overí obsah súboru, pôvod odosielateľa neoveruje.

## Voliteľná výmena úprav, kalibrácií a príloh

V režime DEV musí správca na každom počítači otvoriť správu synchronizácie v časti **Databáza** a zvoliť **Zapnúť výmenu záznamov**. Súhlas je lokálny pre kombináciu ciest k databáze a spoločnému priečinku. Vypnutie zastaví rozšírenú výmenu na danom PC. Súbory už uložené v spoločnom priečinku zostanú zachované. Výmena nových meradiel funguje samostatne.

1. V zozname **Meradlá** otvorte dvojklikom kartu. V časti **Akcie → Upraviť meradlo** môže správca alebo dielňa zmeniť popis, výrobcu, model, rozsah, účel, zodpovednú osobu, kategóriu, linku, stanicu a interval. ID, oddelenie a sériové číslo zostávajú pevné.
2. Všetky pracoviská musia mať zhodné ID, oddelenie a sériové číslo meradla. Od tejto verzie sa pri ukladaní vytvára lokálny záznam na prenos aj počas vypnutej výmeny. Po zapnutí sa prenesú aj tieto čakajúce záznamy. Historické kalibrácie a dokumenty uložené pred nasadením sa spätne neexportujú.
3. Na výmenu slúži `Sync/Records-v1`. Správca a dielňa odosielajú aj prijímajú, oddelenie iba prijíma svoje údaje. Dáta a prílohy v priečinku nie sú šifrované. Používajte výhradne anonymizované testovacie údaje a obmedzte prístup k priečinku. SHA-256 kontroluje obsah, neoveruje odosielateľa.
4. Pri súbežných úpravách rovnakej verzie alebo viacerých odlišných kalibráciách v rovnaký deň zostane lokálny stav zachovaný. Stavový riadok ukazuje počet a prvých päť dotknutých ID. Porovnajte na pracoviskách kartu, históriu a audit. Konflikty sa automaticky neprepisujú. Pri chýbajúcej väzbe systém skúsi prenos v nasledujúcom cykle znova.
5. Prepojenie prílohy s kalibráciou kontroluje dátum, číslo certifikátu, výsledok aj vykonávateľa.

## Príjem a výdaj na viacerých počítačoch

Po zapnutí výmeny záznamov používajú roly Administrátor a Dielňa aj priečinok `Sync/Receipts-v1`. Prenášajú sa nové príjmy, úpravy hlavičky, prechody stavov, storná a výdaje po jednotlivých meradlách. Súčasťou sú mená, poznámky a čas operácie. V DEV používajte výlučne anonymizované údaje. Kontrolný súčet nezaručuje identitu odosielateľa.

- Ak chýba niektoré meradlo, nezaloží sa neúplný príjem. Pri chýbajúcej kalibrácii počká príslušná operácia. Po doplnení údajov sa prenos opakuje automaticky.
- Staršie identické príjmy na oboch pracoviskách môžu pokračovať novou operáciou. Samotné staré záznamy sa spätne neodosielajú. Ak jednému pracovisku chýba história, správca môže po zálohovaní oboch databáz použiť **Načítať spoločnú zálohu**. Táto funkcia prepne aktívnu evidenciu. Samostatné lokálne zmeny nezlúči.
- Pri nezávislom vytvorení rovnakého čísla alebo rozdielnych zmenách tej istej verzie skontrolujte čísla príjmov v stavovom riadku. Porovnajte na oboch pracoviskách kartu, históriu a audit. Konflikty sa neprepisujú automaticky.

## Firemný počítač bez správcovských práv

Desktopové EXE používa úroveň `asInvoker`. Spúšťač a predvolená lokálna evidencia používajú profil prihláseného používateľa. Nastavenie spoločného priečinka a zapnutie výmeny vyžaduje rolu Administrátor vo VCK v príslušnom používateľskom profile. Na každodenný príjem a výdaj stačí rola Dielňa a oprávnenia na čítanie, vytváranie a premenovanie súborov v spoločnom priečinku. Mobilný DEV server na túto výmenu nie je potrebný. Firemné pravidlá pre spúšťanie aplikácií a prístup do siete spravuje IT.

## Spoločné účty pri štarte DEV

Na zdrojovom PC vytvorte zdroj v časti Používatelia. Na každom ďalšom profile Windows raz nastavte synchronizovaný priečinok a v časti Používatelia zvoľte Pripojiť k zdroju. Párovací kód odovzdajte súkromne. Už spárované profily použijú existujúce nastavenie.

Pripojený počítač pri štarte automaticky overí podpísaný zoznam zo synchronizovaného priečinka. Ide o poslednú kópiu sprístupnenú službou OneDrive. Zmeny sa prejavia po synchronizácii a ďalšom prihlásení. Aplikácia sa sama neprihlasuje do služby Microsoft. Ak priečinok chýba, obnovte synchronizáciu a kliknite na Skúsiť pripojenie znova. Lokálny administrátor zostáva dostupný.

Len na vlastnom profile Windows môžete pri prihlásení spoločného účtu zvoliť Zapamätať spoločný účet na 30 dní. Kto má prístup k odomknutému profilu, môže otvoriť aj tento účet. Funkcia je predvolene vypnutá a nevzťahuje sa na lokálneho administrátora ani zdrojový PC. Windows chráni dočasné potvrdenie pre daný profil. Heslo sa neukladá. Zatvorenie okna ponechá voľbu v platnosti. Môj účet → Odhlásiť sa ju zruší. Pri zmene hesla, oprávnení alebo deaktivácii ďalšie overenie pôvodné potvrdenie odmietne.
