# Priama kontrola Microsoft Graph (DEV)

Tento modul číta hlásenia z konkrétneho SharePoint priečinka Sync/WorkstationStatus-v1. Nenahrádza synchronizačný protokol ani databázový server. Nepoužíva aplikačné heslá, nezapisuje cez Graph a neukladá tokeny na disk.

IT musí schváliť testovacie úložisko, zaregistrovať single-tenant public desktop client v Microsoft Entra ID s redirect URI http://localhost a delegovaným oprávnením Microsoft Graph Files.Read. Prístup ku konkrétnej knižnici podlieha oprávneniam prihláseného používateľa a pravidlám Conditional Access; pri zamietnutí sa nepridávajú širšie oprávnenia bez IT.

V Dashboard → Pripojiť overenie cloudu (Microsoft) správca zadá Tenant ID, Client ID, Drive ID, Item ID priečinka Sync/WorkstationStatus-v1 a očakávaný počet PC. Použije firemné prihlásenie v systémovom prehliadači. Všetky testovacie stanice musia mať aktualizovaný build a zapnutú spoločnú výmenu. Kontrola každých približne 60 sekúnd počas prihlásenej relácie. Reporty staršie ako tri minúty, chýbajúce alebo nezhodné odtlačky a chyby neumožnia potvrdenie zhody. Odtlačok pokrýva logické polia meradiel, kalibrácií, väzby príloh a základné údaje príjmu/výdaja, nie kompletný audit ani externé kalibrácie. Kontrola nie je atomický cloud snapshot. Na produkčný real-time je potrebné centrálne transakčné API a databáza.

Iba anonymizované schválené DEV údaje. Žiadne tokeny alebo firemné identifikátory do verejného repozitára.
