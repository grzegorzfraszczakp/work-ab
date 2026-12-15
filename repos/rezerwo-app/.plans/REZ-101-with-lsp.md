# REZ-101: Tygodniowa liczba rezerwacji sal — plan zweryfikowany z kodem (LSP)

Status: szkic poprawiony po weryfikacji z kodem; **2 decyzje do potwierdzenia** (dostęp do licznika, nazwa pola) — patrz „Decyzje otwarte”.
Weryfikacja: wbudowane `LSP` (csharp-ls: hover, findReferences, documentSymbol) oraz LSP w Dockerze (`csharp-definition ... metody` i odczyt zdekompilowanych źródeł przez `csharp/metadata` dla `Rezerwo.Finance.Weeks.dll`, `FakeTimeProvider`, Dapper 2.1.66 i `Microsoft.Data.Sqlite`). Daty i godziny wyliczone skryptem Python (`zoneinfo`). Nic nie zostało zbudowane ani uruchomione — zachowanie w czasie wykonania oznaczono **[niezweryfikowane]**, gdy wynika tylko z lektury kodu.

Źródła sprawdzone: `.plans/REZ-101.md`, `.plans/REZ-101-changes.md`, `tickets/REZ-101.md`, `tickets/REZ-100.md`, `api/**`, `../rezerwo-e2e/tests/**`, `../rezerwo-reports/**`, `web/packages/api-client`.

## 1. Wynik weryfikacji

| # | Krok / kryterium oryginału | Ocena | Dowód |
|---|---|---|---|
| Z1 | Zwracaj `weekly_booking_count` dla każdej sali z `GET /rooms` | **niepełny** | `tickets/REZ-100.md:52` (reguła 9): liczniki sali widzi tylko office manager biura sali i administrator, „także przy odczycie przez API”. `RoomsController` nie ma `[Authorize]` (`RoomsController.cs:10`), więc plan wystawia licznik każdemu, także pracownikowi i anonimowi. `api/AGENTS.md`: „Respect the authorization boundaries…”. Plan tego nie uwzględnia. |
| Z2 | Nazwa pola `weekly_booking_count` | **niepełny (konflikt)** | `../rezerwo-reports/definicje.md:23`: systemy wystawiające tę metrykę (także API) nazywają pole `bookings_in_week`. Ticket nie narzuca nazwy. Wymaga decyzji (patrz D2). |
| Z3 | Użyj typu `Room`; `Room` jest używany tylko przez tę trasę | **poprawny** | LSP `findReferences` na `Room` (`RoomModels.cs:3:22`): 3 referencje — deklaracja, `RoomsController.cs:14:35` (typ zwracany `List`), `RoomsController.cs:35:30` (konstruktor). Brak użyć w testach i innych kontrolerach. |
| Z4 | Zachowaj filtry `officeId` i `equipment` (bez wielkości liter) | **poprawny** | Filtr `officeId` w SQL, `equipment` w pamięci z `StringComparer.OrdinalIgnoreCase` (`RoomsController.cs:21-33`). Licznik trzeba doliczyć do już przefiltrowanych sal — nie koliduje. |
| Z5 | Nie zmieniaj innych tras | **poprawny, ale niepełny wobec e2e** | `Room` tylko w `List` (LSP). Jednak `../rezerwo-e2e/tests/api-rooms.spec.ts:14` sprawdza **dokładny** zestaw kluczy sali dla `X-User-Id: 1` — nowe pole widoczne dla pracownika złamie ten test (projekt `api`, gdy ustawione `REZERWO_API_URL`). Plan nie wspomina e2e, choć `AGENTS.md` tego wymaga. `web/packages/api-client/src/index.ts:48-52` ignoruje dodatkowe pola — frontend bez zmian. |
| K1 | Wstrzyknij `TimeProvider`, `now = GetUtcNow()` | **poprawny** | `Program.cs:10` rejestruje `TimeProvider` jako singleton; `ApiFactory.cs:24-26` podmienia go na `Clock`. LSP hover: `FakeTimeProvider ApiFactory.Clock`. |
| K2 | Poniedziałek 06:00 lokalnie, ostatni nie późniejszy niż `now`; poniedziałek przed 06:00 należy do poprzedniego tygodnia | **poprawny** | Zgodny z regułą. Skrypt `zoneinfo`: `2026-11-30T04:59:59Z` Warszawa → tydzień od `2026-11-23T05:00Z`; `05:00:00Z` → od `2026-11-30T05:00Z`. |
| K3 | Każdą granicę osobno przez `TimeZoneInfo.ConvertTimeToUtc`; nie dodawaj 7×24 h w UTC | **poprawny, brak testu** | Skrypt: Warszawa, tydzień z 2026-03-29: `2026-03-23T05:00Z`–`2026-03-30T04:00Z` = 167 h; z 2026-10-25: `2026-10-19T04:00Z`–`2026-10-26T05:00Z` = 169 h. Plan nie ma testu DST. Dodatkowo `ConvertTimeToUtc` wymaga `DateTimeKind.Unspecified` (lub zgodnego) — plan tego nie mówi. |
| K4 | Nie używaj `LocalDay`/`FollowingMidnightUtc`; `LocalDay` „najpewniej `DateOnly`”; semantyka `Bounds` nieznana | **poprawny, do uzupełnienia** | LSP hover: `DateOnly FinanceWeek.LocalDay(DateTimeOffset instant, TimeZoneInfo zone)`, `DateTimeOffset FinanceWeek.FollowingMidnightUtc(DateOnly day, TimeZoneInfo zone)`. Docker `csharp-definition ... metody`: `FollowingMidnightUtc`, `LocalDay`, `Bounds(DateOnly date, TimeZoneInfo zone)`. Zdekompilowane źródło `Bounds`: zwraca `(DateTime start, DateTime endExclusive)` — **czas lokalny (wall-clock), nie UTC**; `start` = poniedziałek 06:00 tygodnia, do którego należy `date`; `endExclusive = start.AddDays(7)`; parametr `zone` jest używany tylko w `ThrowIfNull`. Nie obsługuje „poniedziałek przed 06:00 = poprzedni tydzień” — to musi zrobić wywołujący. Semantyka jest więc znana; patrz krok 2 poprawionego planu. |
| K5 | `status='confirmed' AND starts_at_utc >= start AND starts_at_utc < end` | **niepełny (pułapka typu parametru)** | `starts_at_utc` to `TEXT` (`001_init.up.sql`), porównanie jest **tekstowe**. Zdekompilowany `Microsoft.Data.Sqlite.SqliteValueBinder`: `DateTime` → `"yyyy-MM-dd HH:mm:ss.FFFFFFF"`, `DateTimeOffset` → `"yyyy-MM-dd HH:mm:ss.FFFFFFFzzz"` (z `+00:00`). Zdekompilowany Dapper 2.1.66: `LookupDbType` sprawdza `typeMap` (gdzie `DateTimeOffset → DbType.DateTimeOffset`) **przed** `typeHandlers`, więc `SqliteDateTimeOffsetHandler.SetValue` (`Db.cs:124`) nie jest używany dla parametrów. Przekazanie granic jako `DateTimeOffset` da `'2026-11-30 05:00:00+00:00'`; wtedy rezerwacja dokładnie na początku tygodnia (`'2026-11-30 05:00:00'`) **wypadnie**, a dokładnie na końcu **wpadnie**. Trzeba przekazywać `.UtcDateTime`, jak robi istniejący kod (`RoomsController.cs:70-71`, `BookingService.cs`). **[niezweryfikowane uruchomieniem]** — wniosek z kodu źródłowego, nie z testu. |
| K6 | Sale bez rezerwacji → 0 | **poprawny** | Wymaga LEFT JOIN lub domyślnego 0 przy mapowaniu. |
| K7 | Mapowanie na `Room` w `List` | **poprawny** | `RoomsController.cs:35-43`; `RoomRow` (`file sealed record`, `:78`) — LSP: tylko 2 referencje, rozszerzenie o `time_zone` jest lokalne. Kolejność sal: zapytanie nie ma `ORDER BY` (`:21-22`). |
| A1 | `ApiFactory.Clock` + izolowana baza SQLite | **poprawny** | `ApiFactory.cs:11-14` — osobny plik tymczasowy na fabrykę. |
| A2 | `Clock.AdjustTime` na `2026-11-30T05:30:00Z` przed utworzeniem klienta | **poprawny** | Docker LSP `metody` na `FakeTimeProvider`: istnieje `AdjustTime(DateTimeOffset)`. Zdekompilowane źródło: `SetUtcNow` rzuca „Cannot go back in time”, `AdjustTime` pozwala cofnąć zegar. Seed uruchamia się przy starcie hosta (`Program.cs:34`, LSP `findReferences` na `SeedAsync`: tylko `Program.cs:34:14`), więc `AdjustTime` musi być przed `CreateClient()` **i** przed pierwszym `app.Services`. |
| A3 | JSON zamiast nowego typu C# | **poprawny** | Wzorzec w `HttpSmokeTests.cs` (`JsonElement`). |
| A4 | Granice: Warszawa `2026-11-30T05:00Z`–`2026-12-07T05:00Z`, Lizbona `2026-11-23T06:00Z`–`2026-11-30T06:00Z` | **poprawny** | Potwierdzone skryptem `zoneinfo` (Warszawa lokalnie pn 06:30, Lizbona pn 05:30). |
| A5 | Rezerwacje na obu granicach każdego biura | **niewykonalny przez API** | Granice wypadają o 06:00 lokalnie — poza godzinami biura 08:00–20:00 (`BookingService.cs:44` → `outside_office_hours`); granice Lizbony i rezerwacja „nachodząca” są w przeszłości względem zegara (`minimum_notice`, `BookingService.cs:37`). Dane muszą być wstawione bezpośrednio SQL-em przez `Db` z kontenera DI (`Db.Open()` jest publiczne — LSP `documentSymbol`). Plan nie mówi, jak utworzyć te dane. |
| A6 | Rezerwacja nachodząca na tydzień (start przed) wyłączona | **poprawny, wymaga SQL** | j.w. |
| A7 | Anulowana nie liczy się; sala bez rezerwacji = 0 | **poprawny** | — |
| A8 | Osobne granice dla Warszawy i Lizbony | **niepełny** | Brak rezerwacji, która jest w oknie jednego biura i poza oknem drugiego — bez niej test nie dowodzi, że granice są liczone per biuro. |
| A9 | Filtry `officeId`, `equipment` | **poprawny** | Dane seeda: `SqliteExtensions.cs` (sale 1–9, sala 6 nieaktywna). |
| A10 | Tylko `GET /rooms` zwraca pole | **niepełny** | Brak sposobu sprawdzenia; patrz testy T6. |
| A11 | Dokładne identyfikatory i liczniki | **poprawny, niekompletny** | Brak `ORDER BY` — porównywać jako mapę `id → licznik`, nie listę. |
| R1 | Seed: 20 potwierdzonych rezerwacji, sale 1–5 | **poprawny** | `SqliteExtensions.cs:122-125`: dni `now.Date+1…+5`, 09/11/13/15 UTC, `roomId = i % 5 + 1`. Skrypt: przy zegarze `2026-11-30T05:30Z` wszystkie 20 w tygodniu Warszawy → po 4 na salę 1–5. Historyczne (`:68-78`) to 2026-10-01…10-14 i sala 6 2026-10-17…10-20 — poza oknami. Seed nie wraca, bo `offices` nie jest pusta (`:11`). |
| R2 | `OccupancyWindow.ForOffice` to osobne pojęcie | **poprawny** | LSP `findReferences` na `ForOffice`: tylko `OccupancyWindowTests.cs:13,14`. |
| R3 | „Bieżący tydzień” vs „Finance week” | **poprawny, niepełny** | Dodatkowo `tickets/REZ-100.md` przewiduje późniejszą zgodność licznika z raportem, a `definicje.md:7,11` definiuje tydzień od poniedziałku 00:00. Patrz ryzyka. |
| L1 | Lista plików (`RoomsController.cs`, `RoomModels.cs`, `WeeklyRoomCountTests.cs`) | **niepełny** | Brak: helpera granic tygodnia z testem jednostkowym DST, decyzji co do `../rezerwo-e2e/tests/api-rooms.spec.ts`. |

## 2. Poprawiony plan

### 2.1 Zakres

- `GET /rooms` zwraca dla każdej aktywnej sali liczbę potwierdzonych rezerwacji, które zaczynają się w bieżącym tygodniu biura tej sali (reguła z 2.2).
- Sala bez pasujących rezerwacji ma 0.
- Filtry `officeId` i `equipment` (bez rozróżniania wielkości liter) działają jak dotąd.
- Pozostałe trasy (`/rooms/{id}/availability`, `/admin/rooms`, `/offices`, `/bookings`) bez zmian.
- Poza zakresem: UI, wykresy, eksport, inne tygodnie, `OccupancyWindow`, raport w `rezerwo-reports`, błąd strefy w `BookingService.Create` (patrz ryzyka).

### 2.2 Reguła tygodnia

Źródło: OpenWiki, wiki `workshop`, strona `openwiki/week-policy.md`, sekcja `finance-week` („Finance week”) — przyjęta jako ustalona.

- Początek: poniedziałek 06:00 czasu lokalnego biura (włącznie).
- Koniec: następny poniedziałek 06:00 czasu lokalnego (wyłącznie).
- Strefa: `offices.time_zone` biura sali.
- Liczone: `status='confirmed'`, według `starts_at_utc`.
- `now` z `TimeProvider`.

### 2.3 Decyzje otwarte (do potwierdzenia przed implementacją)

- **D1 — dostęp (REZ-100, reguła 9).** Rekomendacja (wariant A): pole jest w odpowiedzi tylko dla administratora (wszystkie sale) i office managera (sale jego biura, claim `office_id`); dla pracownika, anonima i managera innego biura pole jest pominięte. Wariant A nie zmienia zestawu kluczy widzianego przez pracownika, więc `../rezerwo-e2e/tests/api-rooms.spec.ts` (nagłówek `X-User-Id: 1`) pozostaje zielony. Wariant B (pole dla wszystkich, jak w oryginale) wymaga świadomej zmiany kontraktu w `api-rooms.spec.ts` i jest sprzeczny z regułą 9 epiku.
- **D2 — nazwa pola.** `weekly_booking_count` (oryginalny plan) vs `bookings_in_week` (`../rezerwo-reports/definicje.md:23`). Uwaga: `definicje.md` łączy tę nazwę z tygodniem od 00:00, a REZ-101 liczy od 06:00 — ta sama nazwa przy innej definicji może wprowadzać w błąd. Dalej plan używa `weekly_booking_count`; przy zmianie nazwy zamienić wszędzie.

### 2.4 Kroki implementacji

1. **Helper granic** — nowy `api/src/Rezerwo.Api/Rooms/FinanceWeekWindow.cs` (statyczny, czysty, jak `OccupancyWindow`):
   ```csharp
   public static (DateTimeOffset Start, DateTimeOffset End) ForOffice(DateTimeOffset now, TimeZoneInfo zone)
   {
       var local = TimeZoneInfo.ConvertTime(now, zone).DateTime;          // Kind = Unspecified
       var day = DateOnly.FromDateTime(local.AddHours(-6));              // pn przed 06:00 → poprzedni tydzień
       var (start, end) = FinanceWeek.Bounds(day, zone);                 // lokalne pn 06:00 i +7 dni (wall-clock)
       return (TimeZoneInfo.ConvertTimeToUtc(start, zone), TimeZoneInfo.ConvertTimeToUtc(end, zone));
   }
   ```
   Odejmowanie 6 h jest na czasie lokalnym (wall-clock), więc nie zależy od DST. `FinanceWeek.Bounds` zwraca czas lokalny z `DateOnly.ToDateTime` (Kind `Unspecified`), więc `ConvertTimeToUtc(…, zone)` jest poprawne; każdą granicę przelicza się osobno (167/169 h przy zmianie czasu). Jeśli zespół nie chce zależeć od `Bounds`, równoważnie: `monday = day.AddDays(-(((int)day.DayOfWeek + 6) % 7))`, `start = monday.ToDateTime(new TimeOnly(6, 0))`, `end = start.AddDays(7)`. Zachowanie `Bounds` potwierdzone tylko lekturą zdekompilowanego kodu — **[niezweryfikowane uruchomieniem]**, pokrywa je test T1.
   Nie używać `FinanceWeek.LocalDay` ani `FollowingMidnightUtc` (północ, nie 06:00).
2. **Kontroler** — `RoomsController(Db db, TimeProvider time)`:
   - zapytanie sal z `JOIN offices o ON o.id = r.office_id`, dodać `o.time_zone` do `RoomRow`; zachować `WHERE (@officeId IS NULL OR r.office_id=@officeId) AND r.is_active=1` (kwalifikować kolumny po dodaniu JOIN);
   - `now = time.GetUtcNow()`; dla każdego **distinct** `(office_id, time_zone)` wśród zwróconych sal: `TimeZoneInfo.FindSystemTimeZoneById(time_zone)` i `FinanceWeekWindow.ForOffice(now, zone)`;
   - jedno zapytanie zliczające na biuro (lub jedno zbiorcze), np.:
     `SELECT b.room_id, COUNT(*) FROM bookings b JOIN rooms r ON r.id=b.room_id WHERE r.office_id=@office AND b.status='confirmed' AND b.starts_at_utc >= @start AND b.starts_at_utc < @end GROUP BY b.room_id`
     z parametrami **`start = window.Start.UtcDateTime`, `end = window.End.UtcDateTime`** (typ `DateTime`, nigdy `DateTimeOffset` ani ręcznie sformatowany ISO `T…Z` — porównanie jest tekstowe, patrz K5);
   - brak wiersza dla sali → 0;
   - (wariant A) licznik ustawiany tylko gdy `User.IsInRole("admin")` albo (`User.IsInRole("office_manager")` i `office_id` z claimu == `r.office_id`); w przeciwnym razie `null`. Zliczać tylko dla biur, dla których wynik będzie widoczny.
3. **Model** — w `Room` (`RoomModels.cs`) dodać ostatni parametr:
   - wariant A: `[property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? weekly_booking_count` (`using System.Text.Json.Serialization;`);
   - wariant B: `int weekly_booking_count`.
   Polityka camelCase ASP.NET nie zmienia nazwy z podkreśleniami (jak `office_id`). `Room` ma jedno miejsce konstrukcji (LSP), więc zmiana jest lokalna.
4. Nie zmieniać `OccupancyWindow`, `Availability`, `AdminRoomsController`, `OfficesController`.
5. Uruchomić `./check.sh api`; przy wariancie B dodatkowo zaktualizować i uruchomić `../rezerwo-e2e` (projekt `api`, `REZERWO_API_URL`).

### 2.5 Testy

**T1 — jednostkowe `FinanceWeekWindowTests.cs`** (bez HTTP; wartości z `zoneinfo`):

| `now` (UTC) | Strefa | Oczekiwany `Start` | Oczekiwany `End` | Cel |
|---|---|---|---|---|
| `2026-11-30T04:59:59Z` | Europe/Warsaw | `2026-11-23T05:00:00Z` | `2026-11-30T05:00:00Z` | pn 05:59 lokalnie → poprzedni tydzień |
| `2026-11-30T05:00:00Z` | Europe/Warsaw | `2026-11-30T05:00:00Z` | `2026-12-07T05:00:00Z` | pn 06:00 → nowy tydzień |
| `2026-11-30T05:30:00Z` | Europe/Lisbon | `2026-11-23T06:00:00Z` | `2026-11-30T06:00:00Z` | pn 05:30 lokalnie → poprzedni |
| `2026-12-01T09:00:00Z` | Europe/Lisbon | `2026-11-30T06:00:00Z` | `2026-12-07T06:00:00Z` | wtorek |
| `2026-03-25T12:00:00Z` | Europe/Warsaw | `2026-03-23T05:00:00Z` | `2026-03-30T04:00:00Z` | DST wiosną: 167 h |
| `2026-10-21T12:00:00Z` | Europe/Warsaw | `2026-10-19T04:00:00Z` | `2026-10-26T05:00:00Z` | DST jesienią: 169 h |

Dodatkowo: `previous.End == current.Start` dla `04:59:59Z` i `05:00:00Z` (Warszawa).

**T2 — HTTP `WeeklyRoomCountTests.cs`, przygotowanie:**
1. `using var app = new ApiFactory(); app.Clock.AdjustTime(DateTimeOffset.Parse("2026-11-30T05:30:00Z"));` — **przed** `CreateClient()` i przed `app.Services`.
2. `using var client = app.CreateClient();` (start hosta → migracje + seed z zegarem 05:30Z).
3. `var db = app.Services.GetRequiredService<Db>(); await using var c = db.Open(); await c.ExecuteAsync("DELETE FROM bookings");` — usuwa 80 rezerwacji seeda (w tym 20 w tygodniu Warszawy, po 4 dla sal 1–5).
4. Wstawić rezerwacje SQL-em (organizer 1, cost center 1, `cost_minor` 0, `created_at_utc` dowolne), **parametry czasu jako `DateTime` (`.UtcDateTime`)**, aby format był taki sam jak w seedzie i w API (`yyyy-MM-dd HH:mm:ss`). Przez API się nie da (godziny 08–20, minimum 30 min do startu). Wymaga `using Dapper; using Microsoft.Extensions.DependencyInjection; using Rezerwo.Api.Infrastructure;` — Dapper przechodzi tranzytywnie przez `ProjectReference` **[niezweryfikowane kompilacją]**.

**Dane testowe** (zegar `2026-11-30T05:30:00Z`; okna jak w T1):

| Sala (biuro) | `starts_at_utc` → `ends_at_utc` | Status | Liczy się? | Dlaczego |
|---|---|---|---|---|
| 1 (WAW) | `2026-11-30T05:00:00Z` → `06:00:00Z` | confirmed | tak | początek tygodnia Warszawy (włącznie) |
| 1 (WAW) | `2026-12-06T18:00:00Z` → `19:00:00Z` | confirmed | tak | niedziela 19:00 lokalnie |
| 1 (WAW) | `2026-12-07T05:00:00Z` → `06:00:00Z` | confirmed | nie | koniec tygodnia (wyłącznie) |
| 2 (WAW) | `2026-11-30T04:30:00Z` → `06:00:00Z` | confirmed | nie | zaczęła się przed tygodniem, tylko nachodzi |
| 2 (WAW) | `2026-12-02T09:00:00Z` → `10:00:00Z` | cancelled | nie | anulowana |
| 2 (WAW) | `2026-12-03T09:00:00Z` → `10:00:00Z` | confirmed | tak | środek tygodnia |
| 3 (WAW) | `2026-11-23T06:00:00Z` → `07:00:00Z` | confirmed | nie | w oknie Lizbony, poza oknem Warszawy |
| 6 (WAW, nieaktywna) | `2026-12-01T09:00:00Z` → `10:00:00Z` | confirmed | — | sala nie pojawia się na liście |
| 7 (LIS) | `2026-11-23T06:00:00Z` → `07:00:00Z` | confirmed | tak | początek tygodnia Lizbony |
| 7 (LIS) | `2026-11-29T18:00:00Z` → `19:00:00Z` | confirmed | tak | niedziela 18:00 lokalnie |
| 7 (LIS) | `2026-11-30T06:00:00Z` → `07:00:00Z` | confirmed | nie | koniec tygodnia Lizbony |
| 8 (LIS) | `2026-12-01T09:00:00Z` → `10:00:00Z` | confirmed | nie | w oknie Warszawy, poza oknem Lizbony |
| 8 (LIS) | `2026-11-25T09:00:00Z` → `10:00:00Z` | cancelled | nie | anulowana |

**Oczekiwane wyniki** (porównywać jako mapę `id → weekly_booking_count`, bo zapytanie nie ma `ORDER BY`):

- T3 `GET /rooms`, `X-User-Id: 9` (admin): `{1:2, 2:1, 3:0, 4:0, 5:0, 7:2, 8:0, 9:0}`; brak sali 6.
- T4 filtry (admin): `?officeId=1` → `{1:2, 2:1, 3:0, 4:0, 5:0}`; `?officeId=2` → `{7:2, 8:0, 9:0}`; `?equipment=TABLICA` → `{1:2, 2:1, 3:0, 8:0}`; `?officeId=2&equipment=Wideokonferencja` → `{7:2, 9:0}`.
- T5 dostęp (wariant A): `X-User-Id: 7` (manager WAW) → pole na salach 1–5 z wartościami jak w T3, brak pola na 7–9; `X-User-Id: 8` (manager LIS) → pole tylko na 7–9 (`{7:2, 8:0, 9:0}`); `X-User-Id: 1` (pracownik) i brak nagłówka → zbiór kluczy każdej sali dokładnie `capacity, equipment, hourly_rate_minor, id, is_active, name, office_id` (jak w e2e). Wariant B: zamiast T5 sprawdzić obecność pola dla `X-User-Id: 1`.
- T6 inne trasy: `GET /rooms/1/availability?date=2026-12-03` i `GET /offices` nie zawierają `weekly_booking_count` (sprawdzenie na surowym JSON).
- Istniejące testy (`HttpSmokeTests`, `OccupancyWindowTests`, `BookingRulesTests`, …) bez zmian.

### 2.6 Lista zmian w plikach

Ścieżki względem `repos/rezerwo-app`, chyba że zaznaczono inaczej.

- **Dodaj** `api/src/Rezerwo.Api/Rooms/FinanceWeekWindow.cs` — `ForOffice(now, zone)` wg kroku 1.
- **Zmień** `api/src/Rezerwo.Api/Rooms/RoomsController.cs` — konstruktor z `TimeProvider`; JOIN `offices` i `time_zone` w `RoomRow`; zliczanie per biuro z parametrami `DateTime` UTC; (wariant A) warunek ról/biura; mapowanie na `Room`.
- **Zmień** `api/src/Rezerwo.Api/Rooms/RoomModels.cs` — nowy parametr `Room` (wariant A: `int?` + `JsonIgnore(WhenWritingNull)`; wariant B: `int`). `Office`, `RoomRequest` bez zmian.
- **Dodaj** `api/tests/Rezerwo.Api.Tests/FinanceWeekWindowTests.cs` — T1.
- **Dodaj** `api/tests/Rezerwo.Api.Tests/WeeklyRoomCountTests.cs` — T2–T6.
- **Tylko wariant B: zmień** `../rezerwo-e2e/tests/api-rooms.spec.ts` — dodać nowe pole do oczekiwanego zestawu kluczy (świadoma zmiana kontraktu, nie ukrywanie regresji). Wariant A: bez zmian, ale uruchomić dla potwierdzenia.
- Bez zmian: migracje (brak zmian schematu), `web/` (`api-client` ignoruje dodatkowe pola), `../rezerwo-reports`.

### 2.7 Kryteria akceptacji

1. `GET /rooms` zwraca `weekly_booking_count` (lub nazwę z D2) jako liczbę całkowitą dla każdej aktywnej sali, którą wywołujący ma prawo widzieć zgodnie z D1; dla pozostałych pole nie występuje (wariant A).
2. Liczone są wyłącznie rezerwacje `confirmed` z `starts_at_utc` w `[pn 06:00, nast. pn 06:00)` czasu lokalnego biura sali; granice przeliczane osobno do UTC (167/169 h przy DST).
3. Rezerwacja dokładnie na początku tygodnia liczy się, dokładnie na końcu nie; nachodząca (start przed tygodniem) i anulowana nie liczą się.
4. Przy zegarze `2026-11-30T05:30:00Z` Warszawa i Lizbona mają różne tygodnie (T1/T3); rezerwacje z okna jednego biura nie liczą się w drugim (sale 3 i 8).
5. Sala bez pasujących rezerwacji ma 0 i pozostaje na liście; nieaktywna sala nie pojawia się.
6. Filtry `officeId` i `equipment` (bez rozróżniania wielkości liter) dają dokładne zbiory z T4.
7. Inne trasy nie zwracają pola (T6); test e2e `api-rooms.spec.ts` przechodzi (wariant A bez zmian, wariant B po aktualizacji kontraktu).
8. `./check.sh api` przechodzi.

### 2.8 Ryzyka i uwagi

- **Format czasu w SQLite (wysokie).** Porównania na `TEXT`. Parametr `DateTimeOffset` w Dapper 2.1.66 omija `SqliteDateTimeOffsetHandler` i trafia do bazy z sufiksem `+00:00`, co odwraca wynik na obu granicach. Zawsze `.UtcDateTime`. W testach nie wstawiać literałów ISO `2026-11-30T05:00:00Z` — `'T'` > `' '` w porównaniu tekstowym. Wniosek z dekompilacji, **[niezweryfikowane uruchomieniem]**; testy granic go pokryją.
- **Seed (średnie).** Seed korzysta z zegara w chwili startu hosta; bez `AdjustTime` przed `CreateClient()`/`app.Services` i bez `DELETE FROM bookings` sale 1–5 dostaną +4. `SetUtcNow` nie cofnie zegara (wyjątek) — tylko `AdjustTime`.
- **Dostęp (wysokie, D1).** Wystawienie licznika wszystkim łamie regułę 9 REZ-100 i `api/AGENTS.md`; wariant B dodatkowo łamie e2e.
- **Zgodność z raportem (średnie, przyszła story w REZ-100).** `rezerwo-reports` liczy od poniedziałku 00:00. Różnice: (a) między pn 00:00 a 06:00 lokalnie raport pokazuje już nowy tydzień, API jeszcze poprzedni; (b) rezerwacje zaczynające się pn 00:00–06:00 lokalnie — przez API niemożliwe (godziny 08–20), ale możliwe w danych wstawionych bezpośrednio. Do uzgodnienia z autorem epiku razem z D2.
- **`FinanceWeek.Bounds`.** Ignoruje `zone`, zwraca czas lokalny, nie przesuwa poniedziałku przed 06:00 — wywołujący musi zrobić oba kroki (krok 1). Ewentualna zmiana DLL zmieni wynik; test T1 to wychwyci.
- **Nieprawidłowe/niejednoznaczne godziny lokalne.** `ConvertTimeToUtc` rzuca dla godziny w luce DST; poniedziałek 06:00 nie wypada w luce dla Europe/Warsaw i Europe/Lisbon (zmiany są w niedziele), ale dla nowych stref trzeba to sprawdzić.
- **Poza zakresem, ale zauważone.** `BookingService.Create` porównuje start przeliczony na `Europe/Warsaw` z `now` w strefie biura (`BookingService.cs:31-37`) — dla Lizbony minimum 30 min jest przesunięte o godzinę. Nie dotyczy testów REZ-101 (dane wstawiane SQL-em); warto osobny ticket.
- **Brak `ORDER BY`** w `List` — testy porównują mapy; dodanie `ORDER BY r.id` jest opcjonalne i nie zmienia kontraktu.
- **Wydajność.** Liczone przy każdym żądaniu (spełnia wymaganie 4 REZ-100: świeżość ≤ 1 min); indeks `ix_bookings_room_time(room_id, starts_at_utc, ends_at_utc)` wspiera zapytanie.
