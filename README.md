# B3D Metrology Center (pracovný názov)

Interná aplikácia pre Dielňu kalibrácie nástrojov. Špecifikácia R-01 až R-29 je záväzným rozsahom vývoja.

## Stav
Vývojový prototyp, nie schválený metrologický systém. Pred nasadením vyžaduje validáciu R-27 a rozhodnutie o retenčnej politike P-26 (nebola dodaná). Reálne firemné údaje, certifikáty, heslá a zálohy nepatria do Git repozitára.

## Architektúra
C# / ASP.NET Core, centrálna serverová aplikácia, databáza SQLite pre pilot na lokálnom disku servera; pre väčšiu prevádzku posúdiť SQL Server/PostgreSQL. Klienti pristupujú cez HTTPS vo firemnej sieti, nie priamo k databázovému súboru. Excel je vstup/výstup, nie autoritatívna databáza. Roly Dielňa, Administrátor, Oddelenie a samostatná správa účtov Manažérom kvality.

## Dokumentácia
- docs/requirements.md – požiadavky a akceptačné kritériá.
- docs/validation.md – plán validácie.
- src/ – zdrojový kód.

