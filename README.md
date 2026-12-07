# De Zachte Heelmeester

## .NET-tests draaien

Gebruik de .NET 11 SDK en start Docker met Linux-containers op een Intel- of AMD-computer. Voer dit uit in de hoofdmap van het project.

```sh
dotnet test
```

Dit commando start de tijdelijke testdatabase, API, website en lokale mailontvanger. Het voert de 200 .NET-tests uit, inclusief Selenium, en ruimt de containers na afloop op. Voor losse tests met filters of een eigen `.runsettings`-bestand gebruik je `dotnet test GentleHealersApi.Tests/GentleHealersApi.Tests.csproj` met een eigen testomgeving.

## Alle tests draaien

Start Docker met Linux-containers op een Intel- of AMD-computer en voer dit uit in de hoofdmap van het project.

```sh
docker compose -f compose.tests.yml up --build --force-recreate --exit-code-from tests --attach tests
```

Docker levert de juiste versies van .NET, Node, Chromium en ChromeDriver. De eerste build downloadt de benodigde images en packages. De runner maakt verse testdatabases aan, gebruikt een lokale mailontvanger en geeft een foutcode als een test faalt of wordt overgeslagen. De SQL-testdata vervalt zodra de containers stoppen.

De verwachte uitkomst is **270 geslaagde tests**. De vier suites bevatten 13 Node-tests, 57 Vitest-tests, 173 .NET-tests en 27 aanvullende Selenium-tests.

Ruim na afloop de gestopte containers op met `docker compose -f compose.tests.yml down --volumes`.

Op een ARM-computer kun je dezelfde suite draaien via **Actions → Volledige testsuite → Run workflow** op GitHub zodra de workflow op `main` staat. De GitHub-run gebruikt een x64-machine, omdat de SQL Server-image op x86-64 wordt ondersteund. [Ondersteuning van SQL Server-containers](https://learn.microsoft.com/en-us/sql/linux/sql-server-linux-docker-container-deployment?view=sql-server-ver17) · [Handmatige GitHub Actions-run](https://docs.github.com/en/actions/how-tos/manage-workflow-runs/manually-run-a-workflow)
