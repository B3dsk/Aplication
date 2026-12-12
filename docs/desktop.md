# Desktop DEV – VCK-METROLOGY CENTER
Webový modul je pozastavený. Aktívna verzia je natívna Windows Forms aplikácia.

## Spúšťač

Nový spúšťač uprednostňuje `VCK-METROLOGY CENTER.exe`. Pre staršie overené vydania podporuje aj `CCK-MC.exe`. Názov aktualizačného archívu, priečinok údajov a názov databázy ostávajú pôvodné. Staršie spúšťače používajú kompatibilnú kópiu EXE v balíku.

`Spustit_VCK-METROLOGY CENTER.cmd` je jediný štartovací súbor. Nevyžaduje kompiláciu, Visual Studio, .NET SDK ani administrátorské práva. Pri každom spustení skontroluje verejný vývojový prerelease desktop-dev, stiahne hotový Windows x64 ZIP len pri zmene SHA-256, overí digest a spustí EXE. Pri nedostupnom GitHube použije posledný overený lokálny archív. Prvý štart vyžaduje internet. Zdrojový kód sa na klientovi nezostavuje.

GitHub Actions pri úspešnej kompilácii a syntetickom self-teste najnovšieho main aktualizuje rovnaký vývojový kanál. Neúspešná kompilácia alebo testy nepublikujú nový balík. Release poznámky obsahujú skutočný commit zostavenia; desktop-dev je pevný názov distribučného kanála, nie nemenné vydanie. Pri výmene assetu môže byť krátko nedostupný; launcher použije cache. SHA-256 z GitHubu overuje integritu, nie nezávislý podpis vydavateľa.

## Testovanie
Pilot umožňuje import do novej lokálnej databázy, prezeranie, hľadanie a ručné vytvorenie/otvorenie Excelu. Údaje sú oddelené od aplikácie v %LOCALAPPDATA%/CCK-MC/data. Ide o jednoužívateľský vývojový režim bez autentifikácie; iba anonymizované testovacie dáta. Nepoužívať na produkciu ani na sieťovom zdieľaní. Úpravy, automatická synchronizácia po úprave, účty, oprávnenia a zvyšné R-01 až R-29 sú predmetom ďalšieho vývoja. Pred produkčným použitím validácia a bezpečnostné posúdenie.
