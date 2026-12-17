# Centrálne účty VCK-MC DEV pre Windows x64

Na skúšobné účty použite jeden stále dostupný počítač alebo server v internej sieti. Správca môže vytvárať účty na každom PC s prístupom k tomu istému serveru. Požiadavky overuje server. Správca sa prihlasuje centrálnym heslom. Miestny admin, manažér kvality ani samotný prístup do OneDrive nemajú oprávnenie meniť centrálny zoznam.

## Server – jednorazovo

1. Rozbaľte [VCK-MC-Accounts.zip](https://github.com/B3dsk/Aplication/releases/download/desktop-dev/VCK-MC-Accounts.zip) na jeden Windows x64 server. Použite súkromný priečinok dostupný iba účtu služby a správcom. Dáta uchovávajte na lokálnom disku mimo synchronizácie. Databázu nezdieľajte cez sieť.
2. Pripravte serverový TLS certifikát s privátnym kľúčom pre interné DNS meno, ktorému klientské počítače dôverujú. Prístup na TCP 7443 povoľte iba z potrebnej internej siete. Službu nevystavujte na internet. V nasledujúcom príklade nahraďte cestu a DNS meno vlastnými hodnotami. V PowerShelli v priečinku s VCK-Accounts.exe nastavte prostredie pre proces.

```powershell
$env:VCK_ACCOUNTS_DB = 'C:\VCKData\accounts-central.db'
$env:ASPNETCORE_Kestrel__Certificates__Default__Path = 'C:\VCKKeys\server.pfx'
$env:ASPNETCORE_Kestrel__Certificates__Default__Password = [System.Net.NetworkCredential]::new('', (Read-Host 'Heslo PFX' -AsSecureString)).Password
.\VCK-Accounts.exe init
.\VCK-Accounts.exe
```

3. Príkaz init sa používa iba pri vytvorení novej databázy. Dvakrát zadajte jedinečné heslo pre centrálneho používateľa admin (6 až 29 znakov; iba DEV, odporúča sa dlhé unikátne heslo). Inicializácia neprepisuje existujúci súbor. Staré lokálne a OneDrive účty sa automaticky neprenášajú. Založte potrebné testovacie účty v centrálnej evidencii.
4. Pri ďalšom spustení nastavte tie isté premenné a spustite iba VCK-Accounts.exe. Proces musí bežať. Pre trvalú dostupnosť nech IT nakonfiguruje automatické spustenie pod vyhradeným účtom so zabezpečeným uložením hesla certifikátu. Reštart servera zruší relácie, účty ostanú uložené.

## Klient – rovnaká adresa na všetkých PC

Rozbaľte VCK-MC-DEV.zip. IT môže nastaviť premennú VCK_ACCOUNTS_URL hromadne cez správu zariadení. Na skúšku spustite z priečinka VCK-MC v PowerShelli nasledujúce príkazy. Použite skutočné DNS meno podľa certifikátu.

```powershell
$env:VCK_ACCOUNTS_URL = 'https://vck-server.example.org:7443'
[Environment]::SetEnvironmentVariable('VCK_ACCOUNTS_URL', $env:VCK_ACCOUNTS_URL, 'User')
& '.\VCK-MC.exe'
```

V prihlasovacom okne skontrolujte názov servera. Prihláste sa ako centrálny admin a otvorte Používatelia → Pridať používateľa. Na druhom PC kliknite na Obnoviť účty alebo sa rovno prihláste novým účtom. Pri rovnakom mene uspeje len prvé vytvorenie. Používajte rovnaké názvy oddelení v evidencii meradiel.

Pri nastavenej adrese sa pri nedostupnom serveri centrálne prihlásenie zastaví. Aplikácia v tomto režime nepoužije lokálne heslo ako náhradu. Ak adresa nie je nastavená, platí pôvodný lokálny alebo párovaný režim. Na návrat odstráňte premennú a spustite aplikáciu z nového prostredia. Lokálna správa nezmení účty na serveri.

Správca sa prihlasuje heslom, jeho serverová relácia trvá najviac 12 hodín. Ostatné účty môžu na vlastnom profile Windows zvoliť zapamätanie do 30 dní. Odhlásenie ukončí reláciu. Deaktivácia a reset hesla zrušia prístup k službe, už otvorené lokálne okná meradiel sa tým nezatvoria. Centrálna služba spravuje len účty. Dáta meradiel a ich synchronizácia zostávajú samostatné. Pred firemnou prevádzkou je potrebné posúdenie IT.
