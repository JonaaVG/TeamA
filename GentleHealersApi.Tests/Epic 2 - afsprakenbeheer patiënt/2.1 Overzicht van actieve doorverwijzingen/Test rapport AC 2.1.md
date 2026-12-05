# Epic 2.1 – Test rapport actieve doorverwijzingen

**Bijgewerkt:** 2026-12-04  
**Resultaat:** Geslaagd

## Uitgevoerde tests

### Controller-unittests

`US_2_1_ReferralOverviewControllerTests`: **3 geslaagd, 0 mislukt**

- De ingelogde patiënt krijgt de eigen lijst met actieve doorverwijzingen.
- Een lege lijst wordt correct teruggegeven.
- Een weigering van de service resulteert in HTTP Forbid.

### Seleniumtests

`US_2_1_ReferralOverviewSeleniumTests`: **10 geslaagd, 0 mislukt**

- **AC 2.1.1:** één en meerdere actieve doorverwijzingen, de getoonde gegevens, lege lijst en fout/herstel.
- **AC 2.1.2:** standaard geldigheidsdatum, geldigheidsdatum per behandeling en behoud van de oorspronkelijke datum na verversen.
- **AC 2.1.3:** een verlopen behandeling verdwijnt uit de actieve lijst en een behandeling blijft actief op de veertiende kalenderdag.

## Niet opgenomen cases

- **TC 2.1.2-04:** een ontbrekende verzenddatum is niet als geldige databasewaarde te maken. `CreatedAt` is verplicht en `ExpiresAt` wordt daarvan afgeleid.
- **TC 2.1.3-03:** de database bewaart geen afzonderlijke latere verzenddatum naast `CreatedAt`; deze situatie is daarom niet afzonderlijk te testen.

Testdata wordt per uitvoering uniek aangemaakt en blijft in de testdatabase staan.
