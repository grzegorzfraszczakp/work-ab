# REZ-101 — analiza wpływu (solo)

Podstawa: `.plans/REZ-101-with-lsp.md` (plan zweryfikowany z kodem, warianty D1/D2).
Tryb: jeden wątek, bez podagentów. Celowo **nie** czytałem `.plans/REZ-101-impact.md` ani `.plans/impact-parallel.md`, żeby analiza była niezależna.

Zakres przeczytany: `rezerwo-app/api/**` (src, testy, migracje, seed), `rezerwo-app/web/packages/api-client`, `web/apps/{admin,booking}/components`, `tickets/REZ-100.md`, `tickets/REZ-101.md`, `context/foundation/zlote-reguly.md`, całe `../rezerwo-e2e` i `../rezerwo-reports`, workflow `../../.github/workflows/rooms-ci.yml`.

## 0. Co zweryfikowałem uruchomieniem

- `./check.sh api` na czystym `rez-101-week-policy`: build OK, **23/23 testów zielonych** (stan bazowy).
- Tymczasowy test-sonda w `api/tests` (usunięty po uruchomieniu, `git status` czysty w `api/`), zegar `2026-11-30T05:30:00Z`:

| Teza planu | Wynik sondy | Status |
|---|---|---|
| K5: parametr `DateTimeOffset` trafia do SQLite z sufiksem `+00:00` | `'2026-11-30 05:00:00+00:00'`; `DateTime` (`.UtcDateTime`) → `'2026-11-30 05:00:00'`; seed zapisuje `'2026-12-05 15:00:00'` | **potwierdzone** (plan oznaczał jako niezweryfikowane) |
| R1: seed daje po 4 potwierdzone rezerwacje dla sal 1–5 w tygodniu Warszawy | `1:4, 2:4, 3:4, 4:4, 5:4` | **potwierdzone** |
| K4: `FinanceWeek.Bounds(DateOnly, zone)` zwraca lokalny pn 06:00 … +7 dni, `Kind=Unspecified`, nie przesuwa „pn przed 06:00” | pn 2026-11-30 → `11-30T06:00..12-07T06:00`; nd 2026-11-29 → `11-23T06:00..11-30T06:00`; śr 2026-03-25 → `03-23T06:00..03-30T06:00` (wall-clock, bez korekty DST) | **potwierdzone** |
| D1: `GET /rooms` bez `[Authorize]` jest dostępne dla każdego | brak nagłówka → 200; `X-User-Id: 999` (nieznany) → 200 | **potwierdzone**; nowy przypadek: nieznany użytkownik też jest anonimem |
| T2 krok 4: Dapper dostępny w projekcie testów tranzytywnie | sonda z `using Dapper;` skompilowała się | **potwierdzone** |
| (nowe) Projekt testów widzi `Rezerwo.Finance.Weeks` | **nie** — `CS0234` przy `using Rezerwo.Finance.Weeks;`. DLL jest kopiowana do `bin/` (runtime działa), ale referencja `HintPath` w `Rezerwo.Api.csproj` nie jest tranzytywna przy kompilacji | **nowa luka** — patrz 3.1 |

Nie uruchomiono: `web` (brak `node`/`npm` w środowisku), `../rezerwo-e2e`, `../rezerwo-reports` (pytest). Wnioski o nich są z lektury kodu — oznaczone **[niezweryfikowane]**.

## 1. Mapa zależności

```
                         ┌──────────────────────────────────────────┐
  OpenWiki finance-week ─┤ REZ-101: GET /rooms + weekly_booking_count│
  (pn 06:00 lokalnie)    └──┬──────────────┬───────────────┬────────┘
                            │              │               │
            rezerwo-app/api │   rezerwo-app/web            │ kontrakt HTTP
   RoomsController.List ────┤   api-client getRooms()      │
   RoomModels.Room ─────────┤     ├─ apps/admin (panel)    ├── rezerwo-e2e/tests/api-rooms.spec.ts
   FinanceWeek.Bounds (DLL) ┤     └─ apps/booking          │      (dokładny zestaw kluczy, X-User-Id: 1)
   TimeProvider / seed ─────┤                              │
   DevAuth (role, office_id)┘                              └── rezerwo-reports/definicje.md
                                                                  (nazwa bookings_in_week, tydzień od pn 00:00,
                                                                   „inne systemy powinny dawać te same wyniki”)
```

### 1.1 rezerwo-app / API

| Element | Rola w zmianie | Wpływ |
|---|---|---|
| `api/src/Rezerwo.Api/Rooms/RoomsController.cs` (`List`, `RoomRow`) | miejsce zmiany | **zmiana**: `TimeProvider` w konstruktorze, JOIN `offices`, zliczanie, (D1-A) warunek ról |
| `api/src/Rezerwo.Api/Rooms/RoomModels.cs` (`Room`) | typ odpowiedzi | **zmiana**: nowy parametr; `Room` ma 1 miejsce konstrukcji (plan, LSP) |
| `api/src/Rezerwo.Api/Rooms/FinanceWeekWindow.cs` | nowy helper | **nowy** |
| `api/lib/Rezerwo.Finance.Weeks.dll` (`FinanceWeek.Bounds`) | źródło granic | zależność binarna, bez kodu źródłowego; zachowanie potwierdzone sondą (sekcja 0) |
| `Program.cs:10` (`TimeProvider` singleton), `ApiFactory.cs` (`FakeTimeProvider`) | czas | bez zmian; DI rozwiąże nowy parametr kontrolera |
| `Infrastructure/DevAuth/DevAuthenticationHandler.cs` | claimy `role`, `office_id` | bez zmian (poza zakresem wg `api/AGENTS.md`); D1-A z niego korzysta. Admin ma też `office_id=1` → warunek musi najpierw sprawdzać rolę `admin` |
| `Rooms/AdminRoomsController.cs` (`AllowedOffice`) | wzorzec autoryzacji per biuro | do **reużycia/wzoru** w D1-A (ta sama logika `admin` ∨ `office_id == room.office_id`) |
| `Infrastructure/Db.cs` (`SqliteDateTimeOffsetHandler`) | konwersja czasu | bez zmian; **nie** działa dla parametrów `DateTimeOffset` (potwierdzone) |
| `Infrastructure/SqliteExtensions.cs` (seed) | dane testowe | bez zmian; testy HTTP muszą usuwać/izolować 20 rezerwacji seeda |
| `db/migrations/001_init.up.sql` | `bookings.starts_at_utc TEXT`, indeks `ix_bookings_room_time` | bez migracji; indeks wspiera zapytanie |
| `Bookings/BookingService.cs` (Create/Update/Cancel) | jedyni pisarze `starts_at_utc` | bez zmian; wszystkie zapisy używają `.UtcDateTime` → format `yyyy-MM-dd HH:mm:ss` spójny z porównaniem tekstowym |
| `Rooms/OccupancyWindow.cs`, `Maintenance/OccupancyCacheKey.cs`, `Billing/BookingExportKey.cs` | inne definicje tygodnia | **bez zmian**, ale patrz 1.4 (ryzyko pomyłki przy reużyciu) |
| `OfficesController`, `RoomsController.Availability`, `BookingsController` | inne trasy | bez zmian; tylko asercja „brak pola” (T6) |

### 1.2 rezerwo-app / web

| Element | Wpływ REZ-101 | Uwagi |
|---|---|---|
| `web/packages/api-client/src/index.ts` (`ApiRoom`, `mapRoom`, `getRooms`) | **brak zmian wymaganych** — `mapRoom` kopiuje tylko znane pola, nadmiarowe ignoruje | Następne zadanie story 1 (panel managera) będzie musiało dodać pole do `ApiRoom`/`Room` |
| `web/apps/admin/components/AdminPage.tsx` | brak | Panel woła `getRooms()` z nagłówkiem `X-User-Id` = `NEXT_PUBLIC_USER_ID ?? "1"` (**pracownik**). Przy D1-A panel w trybie `api` nie dostanie licznika, dopóki nie będzie skonfigurowany jako manager (7/8) lub admin (9). Do zapisania jako wymaganie następnego zadania |
| `web/apps/booking/components/BookingPage.tsx` | brak | Aplikacja pracownika — przy D1-A pole nigdy nie przyjdzie, zgodnie z REZ-100 („dla pracowników nic się nie zmienia”) |
| `web/apps/admin/components/occupancy-caption.ts` | brak | Podpis tygodnia pn–nd (daty, bez godzin). Gdy licznik trafi do panelu, podpis „pn–nd” będzie nieprecyzyjny wobec okna pn 06:00 → pn 06:00 |

**Zauważone przy okazji (przed REZ-101, poza zakresem):** `mapRoom` czyta `officeNames[raw.officeId ?? 0]`, a API zwraca `office_id` → `office` = `"1"` zamiast `"Warszawa"`; test `index.test.ts:20` oczekuje `"Warszawa"`. Z lektury kodu ten test powinien dziś nie przechodzić, a CI (`rooms-ci.yml`, `vitest run --bail 1`) zatrzyma się na nim przed e2e. **[niezweryfikowane — brak node]**. Nie blokuje REZ-101 (API), ale zablokuje zielone CI dowolnego PR, także tego.

### 1.3 rezerwo-e2e

| Plik | Związek | Wpływ |
|---|---|---|
| `tests/api-rooms.spec.ts` | **dokładny** zestaw kluczy `GET /rooms` dla `X-User-Id: 1` | D1-A: bez zmian (pracownik nie widzi pola). D1-B: **wymaga świadomej zmiany kontraktu** (dodać klucz). Projekt `api` działa tylko z `REZERWO_API_URL` — w CI (`rooms-ci.yml`) **nie jest ustawiane**, więc ten test w CI jest pomijany |
| `tests/admin-rooms.spec.ts`, `tests/booking.spec.ts` | UI na danych mock (`apiMode` = `mock`) | brak wpływu (nagłówki kolumn panelu bez zmian w REZ-101) |
| `tests/fixtures/occupancy-response.ts` | odpowiedź „occupancy” z polem **`bookings_in_week`**, granica tygodnia `2026-12-13T23:00:00Z` = pn **00:00** Warszawa | nieużywana (grep: brak importów fixtures/support). Sprzeczna z REZ-101 i co do nazwy (D2), i co do początku tygodnia. Ryzyko: ktoś podłączy ją w następnym zadaniu jako „oczekiwany kontrakt” |
| `tests/fixtures/admin-kpi.json` | grupy `2026-P52/P53`, `nextGroupAt` pn 00:00 | nieużywana; zgodna z `BookingExportKey` (ISO), nie z REZ-101 |
| `tests/support/booking-summary.ts` (`ledgerBucket`) | kubełek tygodnia od pn (data) | nieużywany |
| `tests/fixtures/dashboard-calendar.ts`, `finance-csv.ts`, `recurring-booking.ts` | kalendarz/eksport | nieużywane, bez wpływu |
| `README.md` „Admin — office manager”, krok 3 | „po podłączeniu API sprawdź, że dane są ograniczone do biura managera” | **ręczny** krok — reguła 9 REZ-100 nie ma automatycznego testu e2e |

### 1.4 rezerwo-reports

| Plik | Definicja tygodnia / nazwa | Relacja do REZ-101 |
|---|---|---|
| `definicje.md` | tydzień: pn **00:00**–koniec nd, strefa biura; pole **`bookings_in_week`**; „inne systemy … powinny dawać te same wyniki” | **konflikt** z regułą finance-week (06:00) i z nazwą `weekly_booking_count` |
| `raport_tygodniowy.py` (`_week_bounds`) | pn 00:00 lokalnie, poprawnie przez `zoneinfo` (DST OK) | liczby będą się różnić od API w oknie pn 00:00–06:00 lokalnie (i dla rezerwacji startujących w tym oknie, możliwych tylko poza API) |
| `tests/test_raport.py::test_report_shows_new_week_at_0030_on_monday_office_time` | **jawnie** asertuje, że pn 00:30 to już nowy tydzień | bezpośrednio sprzeczny z REZ-101 — przy story „zgodność z raportem” któryś test będzie musiał się zmienić |
| `raport_tygodniowy.py` (`_utc`) | parsuje `T…Z` i `yyyy-MM-dd HH:mm:ss` | zgodny z formatem zapisu API — brak wpływu |
| `sql/manager_digest.sql` | pn 00:00 na dacie lokalnej (`strftime('%w')`), tabela `room_occupancy_day` | inna definicja; tabeli nie ma w schemacie aplikacji |
| `sql/room_history.sql` | `%Y-P%W` (tydzień od pn, numeracja **nie** ISO, tydzień 00) | niezgodny z `BookingExportKey` (ISO `P01`) i z REZ-101 |
| `sql/office_utilization.sql` | `date_trunc('week' …)` — składnia PostgreSQL, tabela `booking_fact` | nie działa na SQLite (wbrew `rezerwo-reports/AGENTS.md`); poza zakresem |
| `exports/finance_partition.py` | 7-dniowe kubełki od 2025-01-06 (pn) | inna definicja „finance” — **nie** 06:00, mimo nazwy; łatwo pomylić z finance-week |
| `exports/rolling_activity.py`, `sql/data_freshness.sql` | kroczące 7 dni | inna semantyka |

**Wniosek:** REZ-101 nie wymaga zmian w `rezerwo-reports`, ale wprowadza **trzecią** obowiązującą definicję tygodnia (obok pn 00:00 i ISO). Story „zgodność z raportem” z REZ-100 jest dziś niewykonalne bez decyzji, która definicja wygrywa.

### 1.5 Definicje tygodnia w trzech repozytoriach (zestawienie)

| Miejsce | Początek tygodnia | Używane przez |
|---|---|---|
| OpenWiki `finance-week` → REZ-101 | pn **06:00** lokalnie | `GET /rooms` (nowe) |
| `FinanceWeek.Bounds` (DLL) | pn 06:00 lokalnie (wall-clock, wymaga dnia) | helper REZ-101 |
| `FinanceWeek.LocalDay` / `FollowingMidnightUtc` | północ lokalna (doba) | `RoomsController.Availability` |
| `OccupancyWindow.ForOffice` | pn 00:00 lokalnie | tylko test |
| `OccupancyCacheKey.ForOffice` | pn (epoka 2025-01-06), data lokalna | Maintenance |
| `BookingExportKey.Build` | ISO 8601 (pn 00:00), `Pnn` | Billing |
| `definicje.md`, `raport_tygodniowy.py`, `manager_digest.sql` | pn 00:00 lokalnie | raporty |
| `room_history.sql` | `%W` (pn, nie ISO) | raporty |
| `occupancy-caption.ts`, fixtures e2e | pn (daty) / pn 00:00 | panel, e2e (nieużywane) |

## 2. Miejsca wymagające zmian

### 2.1 Obowiązkowe (REZ-101)

1. **Dodaj** `api/src/Rezerwo.Api/Rooms/FinanceWeekWindow.cs` — `ForOffice(now, zone)`: lokalny czas → `AddHours(-6)` → `DateOnly` → `FinanceWeek.Bounds` → `ConvertTimeToUtc` dla każdej granicy osobno. Zachowanie `Bounds` potwierdzone sondą.
2. **Zmień** `RoomsController.cs` — konstruktor `(Db db, TimeProvider time)`; JOIN `offices` z kwalifikacją kolumn (`r.office_id`, `r.is_active`); `time_zone` w `RoomRow`; zliczanie per distinct biuro z parametrami **`DateTime`** (`.UtcDateTime`) — potwierdzone, że `DateTimeOffset` psuje obie granice.
3. **Zmień** `RoomModels.cs` — nowy parametr `Room` (D1-A: `int?` + `[property: JsonIgnore(Condition = WhenWritingNull)]`; D1-B: `int`).
4. **Dodaj** `api/tests/Rezerwo.Api.Tests/FinanceWeekWindowTests.cs` i `WeeklyRoomCountTests.cs` (T1–T6 z planu + uzupełnienia z sekcji 3).

### 2.2 Warunkowe

| Warunek | Zmiana |
|---|---|
| D1-B (pole dla wszystkich) | `../rezerwo-e2e/tests/api-rooms.spec.ts` — dodać klucz do oczekiwanego zestawu, z opisem w PR jako świadoma zmiana kontraktu |
| D2 = `bookings_in_week` | zamiana nazwy w kodzie, testach i (D1-B) e2e; dodatkowo uzgodnić, czy ta sama nazwa przy innej definicji tygodnia nie wprowadza w błąd (`definicje.md:23` obiecuje te same wyniki) |
| Testy unitowe mają wołać `FinanceWeek` bezpośrednio | `Rezerwo.Api.Tests.csproj` — dodać `<Reference Include="Rezerwo.Finance.Weeks"><HintPath>../../lib/Rezerwo.Finance.Weeks.dll</HintPath></Reference>` (inaczej `CS0234`, potwierdzone). Niepotrzebne, jeśli testy wołają tylko `FinanceWeekWindow` |

### 2.3 Poza REZ-101, ale wynikające z wpływu (do zgłoszenia jako osobne tickety / notatki)

- **Panel managera (następne zadanie story 1):** `ApiRoom`/`Room` w `api-client` + kolumna w `AdminPage.tsx`; konfiguracja `NEXT_PUBLIC_USER_ID` jako manager/admin (przy D1-A); poprawa podpisu tygodnia w `occupancy-caption.ts`; aktualizacja nagłówków w `rezerwo-e2e/tests/admin-rooms.spec.ts` (dziś dokładna lista 4 kolumn).
- **Zgodność z raportem (story 1, później):** decyzja 00:00 vs 06:00 i nazwa pola; zmiana `definicje.md` + `test_report_shows_new_week_at_0030…` albo zmiana reguły API.
- **`api-client` `mapRoom` / `office_id`** — prawdopodobny czerwony `vitest` w CI (1.2).
- **`BookingService.Create`** — `minimum_notice` liczony z `Europe/Warsaw` zamiast strefy biura (już opisane w planie).
- **Nieużywane fixtures e2e** z `bookings_in_week` i pn 00:00 — usunąć albo opisać, żeby nie stały się „kontraktem” przez przypadek.

## 3. Luki w testach

### 3.1 Luki w planie testów REZ-101 (`REZ-101-with-lsp.md` §2.5)

| # | Luka | Dlaczego ważne | Propozycja |
|---|---|---|---|
| L1 | **Nieznany użytkownik** (`X-User-Id: 999`) nie jest w T5 | sonda: dostaje 200 jako anonim; przy D1-A musi nie widzieć pola | dodać do T5 obok „brak nagłówka” |
| L2 | **Admin z `office_id=1`** — T3 sprawdza admina tylko pośrednio | błędna implementacja „najpierw `office_id`, potem rola” ukryje licznik admina dla Lizbony | asercja w T3: admin widzi pole na salach 7–9 (już w mapie, ale warto nazwać przypadek w teście) |
| L3 | Brak testu, że licznik reaguje na **operacje przez API** | cały test używa INSERT SQL; nic nie sprawdza, że rezerwacja utworzona/edytowana/anulowana przez `BookingService` (format `yyyy-MM-dd HH:mm:ss`) jest liczona spójnie | jeden test: zegar wtorek 09:00Z, `POST /bookings` w środę 10:00 lokalnie → +1; anulowanie → −1; edycja na następny tydzień → −1 |
| L4 | Testy unitowe nie mogą wołać `FinanceWeek` bezpośrednio | `CS0234` (potwierdzone) — kto napisze test „kontraktowy” na DLL, dostanie błąd kompilacji | albo testować tylko `FinanceWeekWindow`, albo dodać `Reference` do csproj testów (2.2) |
| L5 | **DST tylko w teście jednostkowym** | T1 pokrywa 167/169 h, ale nic na poziomie HTTP nie sprawdza strefy pobranej z bazy | wystarczy T1 + T3 (Lizbona ≠ Warszawa); świadomie akceptowalne, zapisać jako uzasadnienie |
| L6 | **Wyłącznie dwie strefy** (UTC+0/+1) | `ConvertTimeToUtc` rzuca dla godziny w luce DST; pn 06:00 dla WAW/LIS nie wpada w lukę, ale nowe biuro może | test jednostkowy z hipotetyczną strefą nie jest potrzebny teraz; dopisać ryzyko do `.knowledge/` po implementacji |
| L7 | Brak testu, że **seed nie przecieka** | jeśli ktoś pominie `DELETE FROM bookings`, sale 1–5 dostaną +4 (potwierdzone) — wtedy test i tak padnie, więc to samo-wykrywalne | brak akcji; zostawić komentarz w teście, dlaczego jest `DELETE` |
| L8 | Format `T…Z` w danych | porównanie tekstowe; wszyscy pisarze w API używają spacji, ale `rezerwo-reports/tests` i ręczne importy używają `T…Z`. Rezerwacja zapisana jako `'2026-11-30T05:00:00Z'` jest > `'2026-11-30 05:00:00'` niezależnie od godziny | w testach REZ-101 wstawiać wyłącznie przez `DateTime`; ryzyko danych spoza API opisać w PR (bez testu — schemat nie wymusza formatu) |

### 3.2 Luki istniejące, które REZ-101 uwidacznia

| # | Luka | Gdzie |
|---|---|---|
| E1 | Kontrakt `GET /rooms` w e2e **nie działa w CI** | `rooms-ci.yml` nie ustawia `REZERWO_API_URL` ani nie uruchamia API → projekt `api` jest pomijany. Zmiana kontraktu (D1-B) przejdzie CI niezauważona; trzeba ją uruchomić lokalnie: `REZERWO_API_URL=http://localhost:5078 npm test -- --project api` |
| E2 | `api-rooms.spec.ts` sprawdza **tylko pracownika** | brak e2e dla managera/admina → reguła 9 REZ-100 („także przy odczycie przez API”) pokryta tylko testami HTTP w `rezerwo-app` |
| E3 | Ograniczenie danych do biura managera jest **ręcznym** krokiem | `rezerwo-e2e/README.md`, „Admin — office manager”, krok 3 |
| E4 | Brak testu zgodności API ↔ raport | REZ-100 zapowiada; dziś obie strony mają własne testy z przeciwnymi asercjami dla pn 00:00–06:00 |
| E5 | Prawdopodobnie czerwony `vitest` (`api-client` `office_id`) | `web/packages/api-client/src/index.test.ts:20` vs `index.ts:52` **[niezweryfikowane — brak node]**; blokuje job `e2e` w CI (`needs: unit`) |
| E6 | `HttpSmokeTests` używa `X-User-Id: 1` dla `/rooms` | przy D1-A smoke nie dotknie ścieżki z licznikiem; nie zmieniać testu, pokrycie daje `WeeklyRoomCountTests` |

## 4. Ryzyka (uzupełnienie planu)

| Ryzyko | Poziom | Uwagi |
|---|---|---|
| `DateTimeOffset` jako parametr SQL | wysokie → **potwierdzone** | z hipotezy stało się faktem; T3 (sala 1 na granicach) wykryje regresję |
| Dostęp do licznika (D1) | wysokie | potwierdzone, że `/rooms` obsługuje anonimów i nieznanych użytkowników jako anonimowych |
| Trzy definicje tygodnia w ekosystemie | średnie | REZ-101 dodaje 06:00; raporty i e2e fixtures mówią 00:00; Billing mówi ISO |
| Kontrakt e2e poza CI | średnie | zmiana kontraktu może przejść PR bez czerwonego testu |
| CI zablokowane przez `vitest` | średnie | niezależne od REZ-101, ale dotyczy PR tej zmiany **[niezweryfikowane]** |
| Zmiana `Rezerwo.Finance.Weeks.dll` | niskie | binarka bez źródeł; T1 to złapie |

## 5. Rekomendacje

1. Przyjąć **D1-A** — zgodny z regułą 9, nie rusza `api-rooms.spec.ts`, nie wymaga zmian w `web`.
2. D2 rozstrzygnąć razem z decyzją 00:00 vs 06:00 dla story „zgodność z raportem”; do tego czasu `weekly_booking_count` jest bezpieczniejsze niż `bookings_in_week` (nie obiecuje zgodności z `definicje.md`).
3. Do planu testów dopisać L1–L3; L4 rozwiązać testowaniem wyłącznie `FinanceWeekWindow`.
4. Przed PR: `./check.sh api` i lokalnie `rezerwo-e2e` z `REZERWO_API_URL` (E1); sprawdzić `vitest` w `web` (E5).
5. Po implementacji zapisać w `.knowledge/`: format czasu w SQLite (Dapper + `DateTimeOffset`), nietranzytywną referencję do DLL, mapę definicji tygodnia (1.5).
