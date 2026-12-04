# Epic 2.1 – Client test rapport actieve doorverwijzingen

**Bijgewerkt:** 2026-12-04  
**Resultaat:** Geslaagd

## Uitgevoerde spec-tests

`PatientReferralOverview.spec.js`: **6 geslaagd, 0 mislukt**

- **AC 2.1.1:** actieve doorverwijzing met specialisme, huisarts en afgiftedatum tonen.
- **AC 2.1.1:** meerdere doorverwijzingen tonen zonder gegevens tussen behandelingen te verwisselen.
- **AC 2.1.2:** per behandeling de geldigheidsdatum tonen.
- **AC 2.1.3:** de lege melding tonen wanneer de API geen actieve doorverwijzingen teruggeeft.
- Een laadfout tonen in plaats van de lege melding.
- Naar de planning van de geselecteerde behandeling navigeren.

De daadwerkelijke selectie van verlopen verwijzingen wordt door de API/database bepaald en valt buiten deze client-spec-tests.
