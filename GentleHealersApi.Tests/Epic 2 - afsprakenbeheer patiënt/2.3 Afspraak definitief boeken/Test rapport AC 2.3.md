# Epic 2 – API Test Report 2.3

**Datum:** 2026-12-04  
**Resultaat:** Geslaagd
**Geautomatiseerd:** 18 geslaagd, 0 mislukt  
**Handmatig:** 2 geslaagd, 0 mislukt

## Uitgevoerde tests

### AC 2.3.1 – Succesvol inplannen en agenderen

`US_2_3_AppointmentBookingSeleniumTests`:

- `TC 2.3.1-01`: Afspraak definitief opslaan en tonen in de agenda van de specialist.
- `TC 2.3.1-02`: Afspraakdetails blijven na verversen beschikbaar.
- `TC 2.3.1-03`: Alleen het laatst geselecteerde tijdslot wordt geboekt.
- `TC 2.3.1-04`: Annuleren slaat geen afspraak op en laat het slot vrij.
- `TC 2.3.1-05`: Een tweede patiënt kan een al geboekt slot niet boeken.

### AC 2.3.2 – Blokkering binnen 24 uur

- `TC 2.3.2-01`: Boeking meer dan 24 uur vooruit wordt toegestaan — **geslaagd**.
- `TC 2.3.2-02`: Handmatig getest — **geslaagd**.
- `TC 2.3.2-03`: Boeking binnen 24 uur wordt door de API geweigerd — **geslaagd**.
- `TC 2.3.2-04`: Handmatig getest — **geslaagd**.

### AC 2.3.3 – Privacy-popup en dossierinzage

`US_2_3_3_PrivacyAndRecordAccessSeleniumTests`:

- `TC 2.3.3-01`: Akkoord toont de waarschuwing en geeft de gekozen specialist toegang.
- `TC 2.3.3-02`: Weigeren slaat geen afspraak op en verleent geen dossierinzage.
- `TC 2.3.3-03`: De popup noemt de gekozen specialist en toegang wordt aan die specialist verleend.
- `TC 2.3.3-04`: Een mislukte boeking na akkoord verleent geen dossierinzage.
- `TC 2.3.3-05`: Alleen de gekozen specialist kan het testdossier lezen.

### AC 2.3.4 – Bevestigingsmail

`US_2_3_4_AppointmentConfirmationEmailTests`:

- `TC 2.3.4-01`: Mailinhoud bevat de juiste afspraakgegevens.
- `TC 2.3.4-02`: Mail bevat de instructies van de gekozen behandeling.
- `TC 2.3.4-03`: Een mailfout maakt de succesvolle boeking niet ongedaan.

### Controller-unit-tests

`US_2_3_AppointmentSchedulingControllerTests` controleert een succesvolle boeking, een afwijzing zonder toestemming, de afwijzing binnen 24 uur en een niet meer beschikbaar tijdslot. **Alle tests geslaagd.**

