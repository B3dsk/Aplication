# Desktop DEV – VCK-METROLOGY CENTER
Webový modul je pozastavený. Aktívna verzia je natívna Windows Forms aplikácia.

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

Na každom počítači nastavte lokálnu evidenciu a rovnaký dôveryhodný spoločný priečinok. Počas behu aplikácie sa ďalšia kontrola spustí 15 sekúnd po dokončení predchádzajúceho cyklu. Import prijíma len nové meradlá. Úpravy, zmazania a kalibrácie sa týmto postupom neprenášajú.

- Administrátor a dielňa odosielajú vlastné nové meradlá a prijímajú nové meradlá z ostatných pracovísk.
- Oddelenie prijíma do lokálnej databázy iba meradlá s názvom svojho oddelenia. Neodosiela súbory a nespúšťa export Excelu, import certifikátov ani zálohovanie.
- Manažér kvality sa výmeny nezúčastňuje.

Prijaté záznamy majú v audite operáciu `sync-create`. Pri rozdielnych údajoch s rovnakým ID skontrolujte pôvodné evidencie. Aplikácia existujúce meradlo neprepíše. Ak sú pri prvom prijatí dve rôzne verzie, vynechá obe a oznámi konflikt.

Súbory v `Sync/InstrumentCreates-v1` obsahujú čitateľné údaje všetkých oddelení. Filter aplikácie neobmedzuje priamy prístup cez súborový systém. Používajte iba anonymizované údaje. Kontrolný súčet overí obsah súboru, pôvod odosielateľa neoveruje.
