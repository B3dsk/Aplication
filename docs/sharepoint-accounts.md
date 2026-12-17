# Spoločné účty cez synchronizovanú knižnicu SharePoint • DEV

Použite VCK-MC-DEV na každom PC. Netreba vlastný server, Entra ID aplikácie ani párovací kód. Predpokladom je funkčná synchronizácia knižnice cez OneDrive. Nezadávajte do VCK heslo Microsoft 365. Používajte výhradne skúšobné účty s jedinečnými heslami.

## Prvý štart

1. VCK použije priečinok uložený pre meradlá. Na novom profile hľadá knižnicu VCK-MC v pripojených knižniciach OneDrive a v prvej úrovni firemného OneDrive. Rozpozná aj názov Plant Maintenance VCK - VCK-MC. Pri jedinom výsledku overte cestu a potvrďte ju. Pri viacerých knižniciach vyberte správnu. Výber platí aj pre synchronizáciu meradiel. IT môže namiesto výberu vopred nastaviť premennú VCK_SHARED_FOLDER na lokálnu cestu k synchronizovanému priečinku. Už uložená cesta má prednosť.
2. Vyberajte priečinok s Database, Certificates a Sync alebo Backups. Nevyberajte samotnú Database. Na novom profile vyčkajte na úplnú synchronizáciu. Ak je nastavená VCK_ACCOUNTS_URL, má prednosť samostatný HTTPS server.
3. Iba na prvom PC sa prihláste lokálnym správcom. Pri štarte sa zobrazí ponuka vytvorenia spoločnej evidencie. Overte, že ešte nebola založená inde. Zvoľte Áno a dvakrát zadajte nové unikátne heslo správcu (8 až 29 znakov, odporúčame dlhšiu náhodnú frázu). VCK pripraví Central_Accounts. Túto možnosť nájdete aj v Používatelia. Pôvodné lokálne účty sa nezdieľajú. Správca musí založiť potrebných používateľov s novými heslami (14 až 29 znakov).
4. V SharePointe obmedzte čítanie Central_Accounts na oprávnených používateľov VCK a úpravy vrátane mazania len na správcov. Skontrolujte aj zdedené práva. Na PC zapnite pre tento priečinok Vždy ponechať v tomto zariadení. Ďalšie PC spustite až po prenose directory.json. Ak sa na nich objaví otázka vytvorenia, odmietnite ju a skontrolujte synchronizáciu.
5. Na všetkých PC teraz zadávate meno a heslo VCK nezávisle od Windows. Účet admin používa heslo vytvorené v kroku 3. Zmena používateľa prebieha cez Môj účet → Odhlásiť sa a nové spustenie. Heslo sa neukladá na automatické prihlásenie v tomto režime. Na správu z iného PC musí mať aj OneDrive príslušného profilu právo na zápis.

## Hranice synchronizácie

Všetky PC používajú spoločnú evidenciu Central_Accounts. Súbory sa overujú pri štarte, pri prihlásení a každých 15 sekúnd počas práce. Čas v spodnej lište označuje kontrolu miestnej kópie. Zoznam Používatelia sa pri zmene obnoví automaticky. Ak je otvorený dialóg, zobrazenie sa obnoví po jeho zatvorení. Pri zmene prihláseného účtu, resete hesla, deaktivácii alebo konflikte sa po dokončení rozpracovanej operácie vyžaduje nové prihlásenie. Ak zoznam nemožno overiť, aplikácia zobrazí upozornenie a kontrolu zopakuje. Ak OneDrive doručí nový zoznam počas lokálneho prihlásenia, VCK vyžiada nové prihlásenie.

Aplikácia číta lokálne dostupné súbory. Zmeny zapisuje ako samostatné podpísané súbory. Úspešný zápis neznamená, že ich služba OneDrive už doručila. Pri strate internetu môže byť kópia staršia. Deaktivácia sa môže prejaviť až po synchronizácii a ďalšej úspešnej kontrole. Zoznam možno znova načítať cez Obnoviť účty.

Pri súbežnej zmene rovnakého účtu VCK odmietne jeho prihlásenie. Po dokončení synchronizácie skontrolujte konflikt, odstráňte konfliktný účet cez správu deaktivovaných a založte ho znova. Pri dvoch aktívnych účtoch rovnakého oddelenia jeden deaktivujte. Pri konflikte directory.json zastavte zmeny a kontaktujte IT. Nikdy nekombinujte dve nezávisle vytvorené evidencie.

Súbory obsahujú mená, roly, oddelenia a solené overovacie hodnoty hesiel vrátane histórie. Údaje nie sú utajené pred čitateľmi priečinka. Kľúč na podpisovanie je chránený heslom správcu. Pri prvom prístupe VCK dôveruje obsahu zvolenej knižnice. Ďalšie spustenia porovnávajú identitu a už načítané zmeny s lokálnym záznamom. Zmeny súborov mimo VCK, chýbajúca história a oneskorenie synchronizácie môžu prihlásenie zablokovať. Zálohujte celú knižnicu. Pri strate alebo prezradení hesla správcu je potrebné zriadiť novú dôveryhodnú evidenciu. Toto riešenie je na testovanie. Pre okamžité odvolanie prístupu a centrálne vynucovanie pravidiel použite službu spravovanú IT.
