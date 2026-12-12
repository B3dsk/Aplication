# VCK-METROLOGY CENTER – importný prototyp
Vývojový príkazový modul, nie produkčný server. Dva hárky: Evidencia meradiel a Príjem meradiel. Hlavičky na riadku 4; údaje od riadku 5. Vyžaduje presnú štruktúru. Originálny súbor neprepisuje. Import prebieha do novej databázy; aktualizácia existujúcej databázy zatiaľ nie je povolená.

Spustenie s .NET 10 SDK:
    dotnet run --project "src/VCK-METROLOGY CENTER.Import" -- self-test
    dotnet run --project "src/VCK-METROLOGY CENTER.Import" -- preview "C:\data\test.xlsx"
    dotnet run --project "src/VCK-METROLOGY CENTER.Import" -- import "C:\data\test.xlsx" "C:\data\CCK-MC.db"

Odvodené Excelové hodnoty (termín, stav termínu, počet dní) nie sú autoritatívne. Funkcie na výpočet termínu sú v kóde, zatiaľ bez GUI. Neznáme údaje zostávajú NULL, všetky importované záznamy vyžadujú manuálnu kontrolu. Kalibračná história obsahuje iba posledný dostupný záznam, nie vymyslené udalosti. Auditné triggery chránia bežné SQL operácie, nie pred správcom databázového súboru. Produkčná ochrana auditu, roly, certifikáty, zálohovanie, e-mail, export, validácia a bezpečnostné posúdenie ešte nie sú hotové. Nepoužívať s reálnymi údajmi.

Testovací Excel a údaje zostávajú mimo GitHubu. Testy generujú vlastné syntetické dáta. Pred verejným commitom musí vlastník potvrdiť, že má oprávnenie zverejniť zdrojový kód interného projektu. Žiadne interné údaje ani interné dokumenty.
