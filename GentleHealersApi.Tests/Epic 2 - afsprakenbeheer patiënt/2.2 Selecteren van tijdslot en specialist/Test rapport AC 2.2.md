# Epic 2 – API Test Report 2.2

**Datum:** 2026-12-04  
**Resultaat:** geslaagd
**Geautomatiseerd:** 23 geslaagd, 0 mislukt  
**Handmatig:** 2 geslaagd, 0 mislukt

## Uitgevoerde tests

- `TC 2.2.3-02`: **Geslaagd – handmatig getest**
- `TC 2.2.3-03`: **Geslaagd – handmatig getest**

## Testdekking

### AC 2.2.1 – Specialist kiezen en tijdsloten tonen

`US_2_2_SelectSpecialistAndTimeSlotSeleniumTests` bevat:

- `TC 2.2.1-01`: Alleen specialisten van het juiste specialisme tonen.
- `TC 2.2.1-02`: Beschikbare dagen en slots binnen openingstijden tonen.
- `TC 2.2.1-03`: Slots op kwartierintervallen tonen.
- `TC 2.2.1-04`: Afwijkende verwijzingsduur gebruiken.
- `TC 2.2.1-05`: Weekschema vernieuwen na keuze van een andere specialist.
- `TC 2.2.1-06`: Melding tonen wanneer geen specialist beschikbaar is.
- `TC 2.2.1-07`: Geen slot tonen als de afspraak niet in de resterende openingstijd past.
- `TC 2.2.1-08`: Geen slots tonen wanneer de locatie de hele week gesloten is.

### AC 2.2.2 – Afspraken en afwezigheid filteren

`US_2_2_SelectSpecialistAndTimeSlotSeleniumTests` bevat:

- `TC 2.2.2-01`: Overlappende slots door een bestaande afspraak filteren.
- `TC 2.2.2-02`: Slots bij gedeeltelijke afwezigheid filteren.
- `TC 2.2.2-03`: Een volledig geblokkeerde dag filteren.
- `TC 2.2.2-04`: Slots aansluitend op een bestaande afspraak beschikbaar laten.
- `TC 2.2.2-05`: Een geannuleerde afspraak niet als blokkade behandelen.
- `TC 2.2.2-06`: Geen slots tonen als de gehele openingstijd geblokkeerd is.
- `TC 2.2.2-07`: Een boeking weigeren als een slot na het laden alsnog bezet raakt.

### AC 2.2.3 – Google Agenda filteren

- `TC 2.2.3-01`: Bezet interval uit Google Agenda filteren. **Geslaagd.**
- `TC 2.2.3-02`: **Geslaagd – handmatig getest.**
- `TC 2.2.3-03`: **Geslaagd – handmatig getest.** De Seleniumtest voor een onbereikbare gekoppelde agenda controleert ook dat geen slots worden aangeboden.

### AC 2.2.4 – Privacy en Free/Busy

`US_2_2_4_GoogleCalendarPrivacyTests` bevat:

- `TC 2.2.4-01`: Alleen de Free/Busy-scope aanvragen.
- `TC 2.2.4-02`: Geen agenda-itemmetadata opslaan.
- `TC 2.2.4-03`: Extra metadata in een Free/Busy-respons negeren.
- `TC 2.2.4-04`: Een bezet interval zonder metadata verwerken.

### Controller-unit-tests

`US_2_2_AppointmentSchedulingControllerTests` controleert het ophalen van de planningscontext en specialisten, en de beschikbaarheidsresponse voor geldige en ongeldige invoer en ontoegankelijke gegevens.
