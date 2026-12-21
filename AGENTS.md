# OurChapter contributor guidance

Use the .NET 10 SDK and OurChapter.sln. Read README.md and docs/development/Implementation-Progress.md before editing. Keep the standalone library under src/BuildingBlock out of product dependencies. Put domain transitions in Domain, application contracts and slices in Application, and provider implementations in Infrastructure. Keep transport handlers thin.

Use UTC through TimeProvider and explicit version checks. Always resolve account, session, tenant, and resource availability before returning private content. Never log credentials, challenge bodies or private payloads. Only use IgnoreQueryFilters for a narrow purpose with explicit authorization or aggregate statistics. Preserve existing migrations. Use a disposable database for testing.

Run dotnet restore, dotnet build -c Release --no-restore and dotnet test -c Release --no-build. Record skipped checks. Never commit secrets, enable automatic production migrations or send actual user mail in tests.
