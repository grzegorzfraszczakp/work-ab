# REZ-101: mapa wpływu zmiany początku tygodnia

Data analizy: 2026-12-15. Gałąź: `rez-101-week-policy`. Kod nie był zmieniany.

## Czego dotyczy zmiana

- Obecnie wszystkie miejsca, które znają pojęcie tygodnia, liczą go od **poniedziałku 00:00** (czasu lokalnego biura albo daty kalendarzowej).
- Plan `.plans/REZ-101.md` wprowadza dla `GET /rooms` tydzień od **poniedziałku 06:00** czasu lokalnego biura (włącznie) do następnego poniedziałku 06:00 (wyłącznie). Chwila w poniedziałek przed 06:00 należy do poprzedniego tygodnia.
- Plan nazywa nowe pole `weekly_booking_count`.

## Najważniejsze wnioski

1. **Dla danego tygodnia liczby się nie zmieniają, zmienia się to, który tydzień jest „bieżący”.** Rezerwacje utworzone przez API i z seeda zaczynają się w godzinach pracy biura (08:00–20:00), więc żadna nie zaczyna się w poniedziałek 00:00–06:00. Różnica pojawia się w oknie poniedziałek 00:00–06:00 czasu lokalnego każdego biura. Wtedy API pokaże poprzedni tydzień, a raport tygodniowy już nowy. Druga różnica dotyczy danych wstawionych z pominięciem API (SQL, testy).
2. **Konflikt z `rezerwo-reports/definicje.md`.** Definicja tygodnia (pn 00:00) i nazwa pola (`bookings_in_week`) różnią się od planu (pn 06:00, `weekly_booking_count`). Epik REZ-100 zapowiada później zgodność licznika z raportem tygodniowym.
3. **Jedyny test, który dziś padnie przez REZ-101**, to kontrakt pól w `rezerwo-e2e/tests/api-rooms.spec.ts`. Powodem jest nowe pole, a nie reguła tygodnia. CI warsztatu nie uruchamia tego testu.
4. Jeśli dla zgodności zmieni się regułę także w raporcie, padną 2 z 6 testów w `rezerwo-reports/tests/test_raport.py`. Sprawdziłem to symulacją.

## Jak sprawdzałem

- Przeczytałem plan, ticket REZ-101 i epik REZ-100, a potem kod trzech repozytoriów. Szukałem `week`, `tydz`, `Monday`, `DayOfWeek`, `ISOWeek`, `%W`, `date_trunc`, `FinanceWeek`, `Occupancy` i podobnych wzorców. Każde trafienie sprawdziłem w kodzie i w miejscach użycia.
- W `rezerwo-reports` uruchomiłem funkcje testowe z `tests/test_raport.py` bezpośrednio w Pythonie, bo `pytest` nie jest zainstalowany. Pominąłem `test_report_without_active_rooms_prints_headers`, który używa `capsys` i nie zależy od granic tygodnia. Uruchomiłem trzy warianty: bez zmian, z podmienionym `_week_bounds` na 06:00 oraz z pełną regułą planu. Pełna reguła dodaje przesunięcie „pn przed 06:00 → poprzedni tydzień”. Skrypty leżą tylko w scratchpadzie sesji, a repozytorium nie zmieniło się.
- Testów .NET i Playwright nie uruchamiałem. Wnioski o nich wynikają z lektury kodu.

---

## 1. `rezerwo-app`

### Ustalenia

| Plik | Symbol | Obecna reguła | Skutek zmiany początku tygodnia |
|---|---|---|---|
| `api/src/Rezerwo.Api/Rooms/RoomsController.cs` | `RoomsController.List`, `RoomRow` | Brak pojęcia tygodnia. Kontroler dostaje tylko `Db`, a zapytanie nie łączy `offices`. | Tu trafia nowa reguła. Trzeba wstrzyknąć `TimeProvider` i pobrać `offices.time_zone`, bo `RoomRow` nie ma strefy. W poniedziałek 00:00–06:00 czasu lokalnego licznik pokaże poprzedni tydzień. Granice liczy się osobno dla Warszawy i Lizbony. |
| `api/src/Rezerwo.Api/Rooms/RoomsController.cs` | `RoomsController.Availability`, `FinanceWeek.LocalDay`, `FinanceWeek.FollowingMidnightUtc` | Granice **dnia** (północ lokalna). | Brak wpływu, bo to granice dnia, nie tygodnia. Wpływ pojawi się tylko przy zmianie DLL `api/lib/Rezerwo.Finance.Weeks.dll`. Plan słusznie zabrania używania tych metod do granic tygodnia. |
| `api/lib/Rezerwo.Finance.Weeks.dll` | `FinanceWeek.Bounds` | Symbol istnieje (`strings` na DLL). | Kandydat do wyliczenia granic. Semantyka opisana w P2. |
| `api/src/Rezerwo.Api/Rooms/OccupancyWindow.cs` | `OccupancyWindow.ForOffice` | Pn 00:00 lokalnie. | Kod produkcyjny tego nie używa, korzysta z tego tylko test. Po REZ-101 w kodzie będą **dwie definicje tygodnia** (00:00 i 06:00). Plan każe nie zmieniać `ForOffice`. Gdyby ktoś „ujednolicił” tydzień przez tę metodę, padnie test z wiersza niżej. |
| `api/tests/Rezerwo.Api.Tests/OccupancyWindowTests.cs` | `Office_local_midnight_rotates_the_bucket` | Oczekuje `current.Start == 2026-12-13T23:00:00Z` (pn 00:00 Warszawa). | Test nie zmieni wyniku, jeśli plan zostanie wykonany tak, jak go napisano. Po przestawieniu `ForOffice` na 06:00 granica wyniesie `2026-12-14T05:00:00Z` i test padnie. |
| `api/src/Rezerwo.Api/Maintenance/OccupancyCacheKey.cs` | `OccupancyCacheKey.ForOffice` | Klucz z **daty** lokalnej, epoka `2025-01-06` (pn). | Nic go nie używa i nie ma testów. Klucz z daty nie wyrazi granicy 06:00: rezerwacja z poniedziałku 00:00–06:00 trafi do nowego tygodnia. To ma znaczenie, jeśli klucz posłuży kiedyś do cache'owania licznika (REZ-100, wymaganie 4: świeżość do minuty). |
| `api/src/Rezerwo.Api/Billing/BookingExportKey.cs` | `BookingExportKey.Build` | Tydzień ISO, czyli pn 00:00 według daty lokalnej. Format `{office}/{rok}/P{tydzień}`. | Nic go nie używa i nie ma testów. Ma inną granicę niż REZ-101. Zmiana dotyczy modułu `Billing`, a `api/AGENTS.md` wymaga przed nią testów opisujących obecne zachowanie. |
| `api/src/Rezerwo.Api/Bookings/RecurrenceSlot.cs` | `RecurrenceSlot.NextWeeklyOccurrence` | +7 dni od daty. | Brak wpływu. |
| `api/src/Rezerwo.Api/Bookings/BookingService.cs` | `BookingService.Create` (`outside_office_hours`) | Odrzuca start przed `offices.opens_at` (08:00 lokalnie). | Przez API nie da się utworzyć rezerwacji zaczynającej się w pn 00:00–06:00. Liczba rezerwacji w danym tygodniu jest więc taka sama w obu regułach. Rezerwacji na granicy pn 06:00 nie da się utworzyć przez `POST /bookings`, więc testy brzegowe z planu muszą je wstawić bezpośrednio do SQLite. |
| `api/src/Rezerwo.Api/Infrastructure/SqliteExtensions.cs` | `SqliteExtensions.SeedAsync` | Rezerwacje o 09, 11, 13 i 15 UTC. 20 nadchodzących zaczyna się od `now.Date + 1` dla sal 1–5, a historyczne leżą w poprzednim miesiącu. | Przy zegarze z planu (`2026-11-30T05:30:00Z`) seed tworzy po 4 potwierdzone rezerwacje dla sal 1–5 w dniach 1–5 grudnia. Wszystkie mieszczą się w tygodniu Warszawy w obu regułach. Sale Lizbony (7–9) nie mają rezerwacji w seedzie. Plan słusznie wymaga usunięcia albo pominięcia seeda przed sprawdzaniem dokładnych liczników. |
| `api/tests/Rezerwo.Api.Tests/ApiFactory.cs` | `ApiFactory.Clock` | Domyślnie `2026-12-01T09:00:00Z` (wtorek). | Obie reguły dają ten sam tydzień. Istniejących testów to nie zmienia. Rozjazd ujawni dopiero zegar ustawiony na pn 00:00–06:00 czasu lokalnego. Plan robi to celowo dla Lizbony (05:30 lokalnie). |
| `api/tests/Rezerwo.Api.Tests/HttpSmokeTests.cs` | `Seeded_http_endpoints_do_not_return_server_errors`, `Lisbon_room_availability_resolves_office_time_zone` | Sprawdzają status 200 i pole `name` przez `JsonElement`. | Brak wpływu. Nowe pole tych testów nie psuje. |
| `web/packages/api-client/src/index.ts` | `ApiRoom`, `mapRoom`, typ `Room` | Mapuje wybrane pola sali. | Nowe pole zostanie zignorowane. Test `index.test.ts` („maps rooms…”, `toEqual` na wyniku mapowania) przejdzie. |
| `web/apps/admin/components/occupancy-caption.ts` | `occupancyCaption` | Etykieta zakresu pn–nd z daty lokalnej. | Nic jej nie używa. Przy regule 06:00 etykieta „7–13 gru” nie pokazuje, że tydzień trwa do pn 14 gru, 06:00. Ma to znaczenie, jeśli trafi do przyszłego UI licznika (poza zakresem REZ-101). |
| `tickets/REZ-100.md` | Story 1 „Później w tym story: zgodność z raportem tygodniowym”, reguła 6 | Odsyła do `rezerwo-reports/definicje.md`. | Plan z 06:00 i nazwą `weekly_booking_count` jest sprzeczny z przyszłym wymaganiem zgodności z raportem (zob. sekcję 3). |

### Przypuszczenia

- **P1. Format `starts_at_utc` w SQLite a testy brzegowe.** Dapper z `Microsoft.Data.Sqlite` zapisuje najpewniej `DateTime` jako tekst ze spacją (`yyyy-MM-dd HH:mm:ss…`), a nie w formacie ISO `T…Z`. Wskazówka: `_utc` w `rezerwo-reports/raport_tygodniowy.py` jawnie akceptuje oba formaty. Jeśli test wstawi rezerwacje jako `2026-11-30T04:59:59Z`, a zapytanie porówna je z parametrem `DateTime`, porównanie tekstowe da zły wynik. Na przykład `'2026-11-30T04:59:59Z' >= '2026-11-30 05:00:00'` jest prawdą, bo `T` > spacja. Przed asercjami na granicach warto odczytać w teście format zapisany przez seed i wstawiać dane w tym samym formacie.
- **P2. `FinanceWeek.Bounds`.** Według `.plans/REZ-101-with-lsp.md` (dekompilacja z wcześniejszej sesji) metoda zwraca lokalny czas (wall-clock) pn 06:00 i +7 dni, ignoruje `zone` i nie przesuwa chwili sprzed 06:00 do poprzedniego tygodnia. W tej sesji potwierdziłem tylko, że symbol istnieje. Semantykę trzeba potwierdzić testem.
- **P3. DST.** Europe/Warsaw i Europe/Lisbon zmieniają czas w niedzielę o 01:00 UTC, więc pn 06:00 nie wypada w luce ani w powtórzonej godzinie. `TimeZoneInfo.ConvertTimeToUtc` nie rzuci wyjątku. Tydzień ze zmianą czasu trwa 167 albo 169 h. Zakładam, że reguły tzdata się nie zmienią.
- **P4. Dane spoza API.** Rezerwacje zaczynające się w pn 00:00–06:00 mogą istnieć w danych spoza API (importy, ręczne SQL, dane produkcyjne). Wtedy liczby w danym tygodniu różnią się między regułami. Nie sprawdzałem, bo nie czytam baz danych.

---

## 2. `rezerwo-e2e`

### Ustalenia

| Plik | Symbol | Obecna reguła | Skutek zmiany |
|---|---|---|---|
| `tests/api-rooms.spec.ts` | test „GET /rooms zwraca uzgodniony zestaw pól sali” | Dokładny zestaw 7 kluczy sali. | **Padnie po REZ-101** z powodu nowego pola, niezależnie od reguły tygodnia. Uruchamia się tylko z `REZERWO_API_URL` (`playwright.config.ts`). Workflow `.github/workflows/rooms-ci.yml` w katalogu warsztatu tej zmiennej nie ustawia, więc w CI test jest pomijany. |
| `tests/admin-rooms.spec.ts` | „pokazuje sale biura i przełącza miasta” | Dane przykładowe z `api-client`, bez API. | Brak wpływu. |
| `tests/booking.spec.ts` | „booking page smoke test”, „completes the mock booking journey” | Dane przykładowe. | Brak wpływu. |
| `tests/fixtures/occupancy-response.ts` | `occupancyAt`, `occupancyResponse` | O `2026-12-13T23:00:00Z` (pn 00:00 Warszawa) oczekuje `bookings_in_week: 1` dla Wisły z rezerwacji `22:59:59Z` i `23:00:00Z`. | Żaden spec go nie importuje, więc dziś nie wpływa na wyniki. Symulacja: reguła 00:00 daje 1, pełna reguła 06:00 daje **2**. Fixture używa nazwy `bookings_in_week`, a nie `weekly_booking_count`. |
| `tests/fixtures/admin-kpi.json` | `nextGroupAt`, `summaryGroups`, `nextGroup` | Grupy tygodni ISO (`2026-P53` → `2027-P01`) i zmiana grupy o `2027-01-04T00:00:00+01:00`. | Nieużywany. Przy regule 06:00 `nextGroupAt` wyniesie `2027-01-04T06:00:00+01:00`. Format grup odpowiada `BookingExportKey`. |
| `tests/fixtures/dashboard-calendar.ts` | `dashboardCalendar.firstDayOfWeek` | `1` (poniedziałek), poziom dnia. | Nieużywany. Brak wpływu, bo dzień tygodnia się nie zmienia. |
| `tests/fixtures/finance-csv.ts` | `financeCsv` | Tydzień oznaczony datą poniedziałku (`2026-12-10` → wiersz `2026-12-07`). | Nieużywany. Etykieta się nie zmienia. Liczby zmieniłyby się tylko dla rezerwacji z pn 00:00–06:00. |
| `tests/support/booking-summary.ts` | `ledgerBucket` | Kubełek = data poniedziałku. | Nieużywany. Działa na poziomie dnia, więc tak jak wyżej. |
| `tests/fixtures/recurring-booking.ts` | `weeklySeries` | +7 dni. | Brak wpływu. |

### Przypuszczenia

- **P5.** Fixtures `occupancy-response.ts` i `admin-kpi.json` wyglądają na przygotowane pod przyszłe scenariusze licznika i KPI. Jeśli zostaną podłączone do spec, ich oczekiwania (pn 00:00, `bookings_in_week`) będą sprzeczne z REZ-101 w obecnym kształcie.

---

## 3. `rezerwo-reports`

### Ustalenia

| Plik | Symbol | Obecna reguła | Skutek zmiany |
|---|---|---|---|
| `definicje.md` | sekcje „Week”, „Bookings in a week”, „Field name in other systems” | Pn 00:00 do końca niedzieli w strefie biura. Pole `bookings_in_week`. Zdanie „Other systems that show these same figures should give the same results.” | **Bezpośredni konflikt z planem** (06:00, `weekly_booking_count`). Po REZ-101 API i raport będą różnie definiować tydzień i różnie nazywać pole. |
| `raport_tygodniowy.py` | `_week_bounds`, `rows_for_report` | Granice pn 00:00. Dzień wybierany z `now` w strefie biura albo z `--tydzien`. | Bez zmian w raporcie: w pn 00:00–06:00 czasu lokalnego raport pokazuje nowy tydzień, a API poprzedni, więc liczby dla tej samej sali się różnią. Poza tym oknem liczby są równe, o ile rezerwacje mieszczą się w godzinach pracy. |
| `raport_tygodniowy.py` | `rows_as_json` | Klucz `bookings_in_week`. | Nazwa różni się od pola API z planu. |
| `raport_tygodniowy.py`, `README.md` | argument `--tydzien` („dowolny dzień tygodnia”) | Data jednoznacznie wskazuje tydzień. | Przy regule 06:00 poniedziałek należy do dwóch tygodni (00:00–06:00 do poprzedniego, reszta do bieżącego). Interfejs „podaj dzień” wymagałby decyzji, który tydzień oznacza data poniedziałku. |
| `tests/test_raport.py` | `test_boundary_and_dst_week_end_are_local_boundaries` | Rezerwacje z nd 23:59:59 i pn 00:00 lokalnie (także w tygodniu ze zmianą czasu) rozdzielone. | Symulacja z regułą 06:00: **FAIL** (wiersz 70, liczba 2 zamiast 1). Pada zarówno przy samej podmianie granic, jak i przy pełnej regule. |
| `tests/test_raport.py` | `test_report_shows_new_week_at_0030_on_monday_office_time` | O pn 00:30 Warszawa raport pokazuje nowy tydzień (2). | Pełna reguła 06:00: **FAIL** (wiersz 54, 1 zamiast 2). Sama podmiana `_week_bounds` bez przesunięcia „pn przed 06:00” daje PASS. Wtedy jednak raport o 00:30 pokazuje tydzień, który zaczyna się dopiero o 06:00, a to też jest błąd. |
| `tests/test_raport.py` | `test_cancelled_…`, `test_report_uses_starts_not_created_at`, `test_json_export_uses_bookings_in_week` | — | PASS w obu regułach. |
| `sql/manager_digest.sql` | CTE `cutoff`, `booking_day_local` | Pn wyliczany z `:local_today`, poziom dnia. | Na poziomie dnia nie da się wyrazić granicy 06:00. Tabela `room_occupancy_day` nie istnieje w migracjach `rezerwo-app`. Nie ma testów ani wywołań. |
| `sql/room_history.sql` | `strftime('%Y-P%W', booking_day_local)` | Numer tygodnia z poniedziałkiem jako pierwszym dniem (SQLite `%W`), poziom dnia. | Jak wyżej. Format `P%W` różni się też od numeracji ISO w `BookingExportKey` i `admin-kpi.json`. |
| `sql/office_utilization.sql` | `date_trunc('week', … AT TIME ZONE office_time_zone)` | Pn 00:00 (składnia PostgreSQL, nie SQLite). | Granica 00:00. Tabela `booking_fact` nie istnieje w migracjach. Nie ma testów. |
| `exports/finance_partition.py` | `partition_key`, `_EPOCH = 2025-01-06` | Partycja tygodniowa z **daty**, rotacja w poniedziałek. | Działa na poziomie dnia, więc wejście z datą nie zmienia wyniku. Test `tests/test_export_contract.py::test_first_batch_after_holiday_rotates_partition` nie zależy od godziny. |
| `exports/rolling_activity.py`, `sql/data_freshness.sql` | `last_week_activity`, `seen_last_week` | Ostatnie 7 dni kroczące. | Brak wpływu, bo nie zależą od początku tygodnia. |

### Przypuszczenia

- **P6.** Następne zadanie w story REZ-100 („zgodność z raportem tygodniowym”) wymusi jedną wspólną definicję tygodnia. Albo raport przejdzie na 06:00, co oznacza zmianę `definicje.md` i 2 testów, albo API na 00:00, co oznacza zmianę planu REZ-101. Wybór należy do właściciela reguły. Zgodnie z `AGENTS.md` źródłem polityki tygodnia jest tylko OpenWiki. Ta analiza tego nie rozstrzyga.
- **P7.** Pliki `sql/*.sql` korzystają z tabel spoza schematu aplikacji (`room_occupancy_day`, `booking_fact`, `room_source`). Prawdopodobnie zasila je osobny proces, którego nie ma w tym checkoucie. Nie wiem, czy liczy `booking_day_local` od północy.

---

## Graf zależności definicji tygodnia

```
OpenWiki finance-week (pn 06:00) ──► .plans/REZ-101.md ──► RoomsController.List (GET /rooms, nowe pole)
                                                              │
                                                              ├─► e2e api-rooms.spec.ts (dokładny zestaw pól) ✗
                                                              └─► web api-client mapRoom (ignoruje pole) ✓

rezerwo-reports/definicje.md (pn 00:00, bookings_in_week) ──► raport_tygodniowy.py ──► tests/test_raport.py
        ▲                                                         (rozjazd z API w pn 00:00–06:00)
        └── tickets/REZ-100.md: „zgodność z raportem tygodniowym” (później w story)

Inne definicje tygodnia pn 00:00, dziś nieużywane w ścieżce produkcyjnej:
  OccupancyWindow.ForOffice (+ test), OccupancyCacheKey, BookingExportKey (ISO),
  web occupancyCaption, e2e fixtures (occupancy-response, admin-kpi, finance-csv, ledgerBucket),
  reports sql/* (manager_digest, room_history, office_utilization), finance_partition
```

## Poza tematem początku tygodnia, ale wynika z REZ-101

- **Kontrakt pola.** Nowe pole łamie `rezerwo-e2e/tests/api-rooms.spec.ts` (ustalenie). Test trzeba zaktualizować w tym samym PR i uzasadnić to zmianą kontraktu, a nie ukrywaniem regresji.
- **Dostęp.** `tickets/REZ-100.md`, reguła 9: liczniki ma widzieć tylko office manager biura sali i administrator, także przez API. Plan dodaje pole do `GET /rooms` dla każdego użytkownika (e2e wywołuje trasę jako `X-User-Id: 1`, czyli pracownik). Ticket REZ-101 tej reguły nie powtarza. Warto to potwierdzić przed implementacją. To przypuszczenie co do intencji: reguła stoi w epiku, nie w zadaniu.
