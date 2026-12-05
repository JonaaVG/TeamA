# Epic 2.6 – Test rapport afsprakenoverzicht

**Datum:** 2026-12-05  
**Resultaat:** Geslaagd  
**Geautomatiseerd:** 8 geslaagd, 0 mislukt

## Uitgevoerde tests

### Controller-unit-tests

`AppointmentsControllerTests`: **3 geslaagd, 0 mislukt**

- Afspraken van de ingelogde patiënt ophalen.
- Een lege afsprakenlijst retourneren.
- Toegang weigeren wanneer de service dit verbiedt.

### Seleniumtests

`US_2_6_PatientAppointmentsSeleniumTests`: **5 geslaagd, 0 mislukt**

- Toekomstige en historische afspraakdetails bekijken.
- Meerdere toekomstige en historische afspraken bekijken.
- Lege toestand tonen wanneer de patiënt geen afspraken heeft.
- Alleen afspraken van de ingelogde patiënt tonen.
- Laadfout onderscheiden van een lege lijst en herstellen na opnieuw proberen.

Testdata wordt per uitvoering nieuw aangemaakt en blijft in de testdatabase staan.
