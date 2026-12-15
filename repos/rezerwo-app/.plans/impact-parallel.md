# REZ-101: mapa wpływu na rezerwo-app, rezerwo-e2e i rezerwo-reports

Podstawa: `.plans/REZ-101-with-lsp.md`. Analiza statyczna kodu wykonana równolegle przez trzech podagentów, po jednym na projekt, w trybie tylko do odczytu. Nic nie zostało zbudowane ani uruchomione. Poprzednia analiza wpływu (`.plans/REZ-101-impact.md`) nie była czytana.

Ścieżki są względne do `repos/`. **[niezweryfikowane]** oznacza wniosek z lektury kodu, bez uruchomienia.

## 1. Podsumowanie

- **rezerwo-app** — zakres zmian z planu jest trafny (`RoomsController`, `RoomModels`, nowy `FinanceWeekWindow`, testy). Brakuje jednak:
  - obsługi błędnej strefy biura; publiczny `GET /rooms` po raz pierwszy zależy od `offices.time_zone`;
  - `LEFT JOIN` zamiast `JOIN`, bo klucze obce nie są egzekwowane;
  - aktualizacji `README.md:109`;
  - kilku przypadków w T5.

  Twierdzenie, że `web/` nie wymaga zmian, jest prawdziwe dla obu wariantów D1.
- **rezerwo-e2e** — zmiana dotyczy tylko `tests/api-rooms.spec.ts`. Wariant A nie łamie e2e. Ten test **nie działa jednak w CI** (`work-ab/.github/workflows/rooms-ci.yml:48` uruchamia go bez `REZERWO_API_URL`), a e2e nie ma testów widoczności pola dla poszczególnych ról.
- **rezerwo-reports** — kod raportu nie wymaga zmian, bo czyta SQLite bezpośrednio i nie korzysta z `/rooms`. REZ-101 jest jednak **już teraz sprzeczny** z normatywnym `definicje.md:3,7,11,23`: tydzień od 00:00 kontra od 06:00, a ta sama nazwa pola niesie inną semantykę.
- **Wątek wspólny dla trzech projektów** — w repozytoriach są co najmniej cztery inne definicje tygodnia, wszystkie od poniedziałku 00:00. Patrz §3.

## 2. Mapa zależności

```
                      OpenWiki: finance-week (pn 06:00 lokalnie)
                                   │ reguła
                                   ▼
┌──────────────────────── rezerwo-app/api ────────────────────────┐
│ RoomsController.List ──► FinanceWeekWindow (nowy) ──► FinanceWeek.Bounds (DLL)
│      │  TimeProvider (Program.cs:10; testy: ApiFactory.Clock)
│      │  Db ──► SQLite: rooms ⋈ offices.time_zone, bookings.starts_at_utc (TEXT)
│      │  claimy Role/office_id (DevAuthenticationHandler.cs:36-39) ──► D1
│      ▼
│ Room (RoomModels.cs:3-11) ──► JSON GET /rooms (+ pole D2)
└─────────────┬───────────────────────────────┬───────────────────┘
              │ HTTP                          │ ta sama baza SQLite (dev.db)
              ▼                               ▼
  web/packages/api-client          rezerwo-reports/raport_tygodniowy.py
  mapRoom odrzuca nowe pole        własna definicja tygodnia (pn 00:00),
  (index.ts:48,51-53)              eksport JSON `bookings_in_week`
              │                               ▲
              ▼                               │ nazwa i semantyka (D2)
  rezerwo-e2e/tests/api-rooms.spec.ts:14      │
  (dokładny zbiór kluczy, X-User-Id: 1)       │
  rezerwo-e2e/tests/fixtures/occupancy-response.ts ── `bookings_in_week`, pn 00:00 (nieużywany)
```

| Od | Do | Rodzaj | Uwagi |
|---|---|---|---|
| `RoomsController.List` | `Room` | jedyne miejsce konstrukcji | `RoomsController.cs:35-43`; brak innych użyć w `api/` |
| `RoomsController` | `TimeProvider` | DI, już zarejestrowany | `Program.cs:10`; nie trzeba nic dodawać |
| `RoomsController` | `offices.time_zone` | **nowa** zależność publicznego endpointu | dziś `GET /rooms` nie dotyka stref |
| `RoomsController` | `Rezerwo.Finance.Weeks` | DLL (`Rezerwo.Api.csproj:8-10`) | dziś używane tylko w `Availability` (`:61-62`) |
| `web/api-client` | `GET /rooms` | HTTP, mapowanie wybranych pól | `index.ts:76`; nowe pole jest ignorowane |
| `rezerwo-e2e` `api-rooms.spec.ts` | `GET /rooms` | HTTP, dokładny zbiór kluczy | tylko projekt `api`, tylko z `REZERWO_API_URL` |
| `rezerwo-e2e` testy UI | `web/` w trybie mock | brak wywołań API | `index.ts:31`; `webServer` przekazuje tylko `PORT` |
| `rezerwo-reports` | SQLite aplikacji | bezpośrednio (`raport_tygodniowy.py:43-54,86`) | kolumny istnieją w `001_init.up.sql`; schemat bez zmian |
| `rezerwo-reports/definicje.md:3,23` | API | **kontrakt normatywny** | wymaga tych samych wyników i nazwy `bookings_in_week` |

## 3. Definicje tygodnia w repozytoriach (wątek przekrojowy)

| Miejsce | Początek tygodnia | Strefa | Używane? |
|---|---|---|---|
| REZ-101 (plan 2.2, OpenWiki) | pn **06:00** lokalnie | biuro sali | nowe |
| `rezerwo-reports/raport_tygodniowy.py:20-25,63` + `definicje.md:7,11` | pn 00:00 lokalnie | biuro sali | tak |
| `rezerwo-reports/exports/finance_partition.py:4,8` | pn wg daty (epoka 2025-01-06) | — | tylko w teście |
| `rezerwo-reports/sql/room_history.sql:3` (`%W`), `manager_digest.sql:2`, `office_utilization.sql:3` | pn wg daty | — | nie (tabele spoza schematu aplikacji) |
| `rezerwo-e2e/tests/fixtures/occupancy-response.ts:1-10` (`bookings_in_week`) | pn 00:00 | Warszawa | nie |
| `rezerwo-e2e/tests/support/booking-summary.ts:1-6` | pn 00:00 | UTC | nie |
| `rezerwo-app/web/apps/admin/components/occupancy-caption.ts:7-12` | pn 00:00 | UTC | nie |

Wniosek: przy D2 = `bookings_in_week` nazwa jest już powiązana z semantyką od północy w dwóch projektach: `definicje.md` i fixture e2e. Dla `occupancy-response.ts` reguła REZ-101 daje 2 rezerwacje zamiast oczekiwanej 1 (przeliczenie agenta e2e). Nieużywane helpery od północy łatwo podłączyć w następnym story (panel) jako podpis licznika.

## 4. Miejsca wymagające zmian

### 4.1 rezerwo-app

| plik:linia | Zmiana | Wariant | W planie? |
|---|---|---|---|
| `api/src/Rezerwo.Api/Rooms/RoomsController.cs:11` | konstruktor `(Db db, TimeProvider time)` | A/B | tak |
| `RoomsController.cs:20-24` | dołączenie `offices`: **`LEFT JOIN`** zamiast `JOIN`, kwalifikacja kolumn, `o.time_zone` | A/B | częściowo (plan: `JOIN`) |
| `RoomsController.cs:25-43` | zliczanie per biuro z parametrami `.UtcDateTime`, domyślne 0, mapowanie na `Room` | A/B | tak |
| `RoomsController.cs:25-43` | warunek roli i biura wg wzorca `AdminRoomsController.cs:64-67`; **nie** dodawać `[Authorize]` na `:10` | A | tak (bez uwagi o `:10`) |
| `RoomsController.cs` (nowy kod) | obsługa `TimeZoneNotFoundException`/`InvalidTimeZoneException` | A/B | **nie** |
| `RoomsController.cs:78-86` | `RoomRow` + `string? time_zone` (nullable przy `LEFT JOIN`) | A/B | tak (bez nullability) |
| `api/src/Rezerwo.Api/Rooms/RoomModels.cs:3-11` | nowy ostatni parametr: A: `int?` + `JsonIgnore(WhenWritingNull)`; B: `int`; nazwa wg D2 | A/B, D2 | tak |
| nowy `api/src/Rezerwo.Api/Rooms/FinanceWeekWindow.cs` | helper granic | A/B | tak |
| nowe `api/tests/Rezerwo.Api.Tests/FinanceWeekWindowTests.cs`, `WeeklyRoomCountTests.cs` | T1–T6 (+ luki z §5.1) | A/B | tak |
| `README.md:109` | tabela endpointów: `GET /rooms` „Anyone”; dopisać widoczność licznika (A) albo nowe pole (B) | A/B | **nie** |
| `context/foundation/zlote-reguly.md:14` | twierdzi „UTC (ISO 8601)”, a w bazie jest `yyyy-MM-dd HH:mm:ss`; brak reguły tygodnia i widoczności liczników | — | **nie** |
| `Program.cs`, `DevAuthenticationHandler.cs`, `check.sh`, `web/**` | bez zmian | — | zgodne |

### 4.2 rezerwo-e2e

| plik:linia | Zmiana | Wariant | W planie? |
|---|---|---|---|
| `rezerwo-e2e/tests/api-rooms.spec.ts:14-22` | bez zmian; test wymusza brak pola dla pracownika, czyli sprawdza regułę 9 | A | tak |
| `rezerwo-e2e/tests/api-rooms.spec.ts:14-22` | dodać klucz do posortowanej tablicy (`weekly_booking_count` na koniec, `bookings_in_week` na początek) i asercję `Number.isInteger(v) && v >= 0` | B | częściowo (bez asercji typu) |
| `rezerwo-e2e/tests/api-rooms.spec.ts` (nowe) | testy widoczności per rola, patrz §5.2 | A (B: admin i anonim) | **nie** |
| `rezerwo-e2e/README.md:22,44` | „exact field set” teraz zależy od roli (A) albo zawiera nowe pole (B); dokumentacja po angielsku | A/B | **nie** |
| `work-ab/.github/workflows/rooms-ci.yml:48` | projekt `api` nie działa w CI; dodać krok z uruchomionym API albo zapisać, że kontrakt sprawdza się ręcznie | A/B (krytyczne dla B) | **nie** |
| `rezerwo-e2e/tests/fixtures/occupancy-response.ts:1-10` | martwy fixture z `bookings_in_week` od północy; nie używać dla REZ-101 albo oznaczyć jako semantykę raportu | D2 | **nie** |

### 4.3 rezerwo-reports

| plik:linia | Zmiana | Kiedy | W planie? |
|---|---|---|---|
| `rezerwo-reports/definicje.md:3` | dopisać wyjątek („API do story zgodności liczy od pn 06:00”) albo zaktualizować definicję | **teraz**, jeśli REZ-101 świadomie odbiega | **nie** |
| `definicje.md:7,11` | 00:00 → 06:00; pn przed 06:00 należy do poprzedniego tygodnia | decyzja o wspólnej definicji | tylko jako ryzyko |
| `definicje.md:23` | wg D2: zmienić nazwę albo zostawić z inną semantyką | razem z D2 | D2 (tylko nazwa) |
| `raport_tygodniowy.py:22,24,63` | `time.min` → `time(6, 0)`; „dziś” lokalnie −6 h; ustalić semantykę `--tydzien` (`:87-93`) | story zgodności | nie (poza zakresem) |
| `raport_tygodniowy.py:72` | dodać `room_id`/`office_id` do eksportu JSON (nazwy sal nie są unikalne) | story zgodności | nie |
| `README.md:14,16`, `tests/test_raport.py:43-54,65-75,91-97` | aktualizacja opisu i testów (świadoma zmiana kontraktu) | story zgodności | nie |
| `exports/finance_partition.py`, `sql/*.sql` | przegląd definicji tygodnia | jeśli wspólna definicja ma objąć całe repozytorium | nie |

Ocena twierdzenia planu „`../rezerwo-reports` bez zmian” (2.6): **trafne dla kodu, niepełne dla kontraktu**. Plan musi wybrać jawnie: (a) wyjątek lub zmiana `definicje.md` teraz, albo (b) zapisana świadoma niezgodność do story zgodności (`tickets/REZ-100.md:34`).

## 5. Luki w testach

### 5.1 rezerwo-app (.NET)

1. **Nieznana strefa** — brak decyzji i testu, gdy `offices.time_zone` jest błędne. Dziś cała lista może wtedy zwrócić 500. Test: biuro z `'Mars/Olympus'` wstawione SQL-em.
2. **Sala z nieistniejącym biurem** — `Db.Open()` nie włącza `PRAGMA foreign_keys` (`Db.cs:55-60` vs `:65`), a admin może zapisać dowolne `officeId` (`AdminRoomsController.cs`). Przy `JOIN` sala znika z listy. Brak testu regresji.
3. **T5 (wariant A) niepełny** — dodać:
   - nieznany `X-User-Id` (`999`, `abc`), czyli anonim;
   - managera WAW z `?officeId=2` (oczekiwane sale bez pola);
   - jawny przypadek „admin ma `office_id=1` (`SqliteExtensions.cs:33`), a widzi licznik Lizbony”.
4. **T6 prawie bezwartościowy** — `/offices` i `/availability` nie używają `Room`, więc test nie może zawieść. Do rozważenia, czy go robić.
5. **T2 krok 3 bez precedensu** — żaden test nie pobiera `Db` z DI ani nie wstawia SQL-em. Dapper powinien przejść tranzytywnie **[niezweryfikowane kompilacją]**.
6. **Kształt JSON dla pracownika** — dziś nie testuje go nic w `api/` (`HttpSmokeTests.cs:16-22` sprawdza tylko status). T5 to naprawia; przy wariancie B potrzebny analogiczny test z nowym kluczem.
7. **Web** — nowe testy nie są wymagane. Opcjonalnie: przypadek „nadmiarowe pole ignorowane” w `index.test.ts`. Uwaga: `index.test.ts:19-21` prawdopodobnie jest **już czerwony** niezależnie od REZ-101. `mapRoom` czyta `officeId`, a API zwraca `office_id` **[niezweryfikowane uruchomieniem]**. To wpływa na `./check.sh web|all`.

### 5.2 rezerwo-e2e

1. **Widoczność per rola (A)** — asercje odporne na dane:
   - admin (9): pole na każdej sali, liczba całkowita ≥ 0;
   - manager WAW (7): pole tylko dla `office_id === 1`;
   - manager LIS (8): odwrotnie;
   - brak nagłówka: 200, brak pola.

   Używać `not.toHaveProperty`, a nie `undefined`.
2. **Spójność bez znajomości liczb** — wartości z `?officeId=1` i `?equipment=tablica` równe wartościom z pełnej listy dla tych samych `id` (porównanie jako mapa); sala 6 nie występuje.
3. **Delta licznika** (opcjonalnie, kruche) — pomiar przed i po `POST /bookings` w sali WAW. Wymaga trybu `serial`, `test.skip` blisko granicy pn 06:00 Europe/Warsaw (liczonej przez `Intl`) i sprzątania. Dokładne granice zostają w testach .NET z `FakeTimeProvider`.
4. **Inne trasy bez pola** — tani test na `GET /offices` i `GET /rooms/1/availability`.
5. Dokładnych liczb nie da się sprawdzać: e2e nie sterują zegarem, a seed zależy od daty utworzenia `dev.db` (`SqliteExtensions.cs:11,122-125`).

### 5.3 rezerwo-reports

- Tylko `Europe/Warsaw` (`tests/test_raport.py:17`); brak Lizbony i kilku biur naraz.
- DST tylko wiosną; brak jesieni (169 h).
- Brak jawnego testu „początek włącznie”; przełączenie tygodnia sprawdzane o 00:30, nie o 00:00.
- Wszystkie dane w formacie `…T…Z`; żaden test nie używa formatu `yyyy-MM-dd HH:mm:ss`, w którym zapisuje API.
- Uproszczony schemat testowy (`:11-16`), niezgodny z `001_init.up.sql:5`.

### 5.4 Między projektami

- **Brak testu zgodności API z raportem.** Propozycja: wspólny zestaw przypadków (`now`, strefa, `starts_at_utc`, oczekiwany licznik) — tabela T1 z planu, pn 00:00–06:00, DST, oba formaty tekstu. Uruchamiany na `rows_for_report(conn, now=…)` oraz na `FinanceWeekWindow`/`GET /rooms` z `FakeTimeProvider`. Bez ID sali w eksporcie raportu łączenie wyników jest trudne.
- **Kontrakt `GET /rooms` nie jest sprawdzany w CI** (§4.2), więc regresja reguły 9 lub zmiana kluczy przejdzie na zielono.

## 6. Ryzyka (zbiorcze)

| Ryzyko | Projekty | Poziom | Źródło |
|---|---|---|---|
| Dostęp D1: wariant B łamie regułę 9 (`tickets/REZ-100.md:52`) i `api/AGENTS.md:11` | app, e2e | wysokie | plan + agenci |
| Kontrakt `/rooms` poza CI (`rooms-ci.yml:48`) | e2e | wysokie dla B | agent e2e |
| Błędna strefa lub brak tzdata → 500 na publicznym `GET /rooms` | app | średnie | agent app |
| `JOIN` ukrywa sale z nieistniejącym biurem (FK nieegzekwowane) | app | średnie | agent app |
| Porównanie tekstowe `starts_at_utc` (API) kontra parsowanie (raport); dane z `T` rozjeżdżają wyniki na granicach; `zlote-reguly.md:14` sugeruje ISO | app, reports | średnie | plan K5 + agenci |
| Ta sama nazwa `bookings_in_week`, inna semantyka (00:00 kontra 06:00) | reports, e2e | średnie | agenci reports i e2e |
| Pn 00:00–06:00: raport i API pokazują różne „bieżące” tygodnie | reports | niskie w praktyce, wysokie dla zaufania | agent reports |
| „Rezerwacje pn 00:00–06:00 przez API niemożliwe” zależy od `offices.opens_at`, nie od stałej reguły | app, reports | niskie | agent reports |
| Następne story (panel): `api-client` domyślnie wysyła `X-User-Id: 1`; `AdminPage.tsx:25` filtruje po nazwie biura, a `mapRoom` zwraca `"1"`; helpery tygodnia od północy (§3) | app (web), e2e | poza zakresem REZ-101 | agenci app i e2e |
| Dwa źródła prawdy o tygodniu: OpenWiki (app) i `definicje.md` (reports) | app, reports | średnie | agent reports |

## 7. Rozbieżności z planem

- **Numery linii** — drobne przesunięcia, dane i liczby zgodne:
  - K5 `Db.cs:124` → `SetValue` jest w `:125-128`;
  - K1 `ApiFactory.cs:24-26` → `:24-28`;
  - R1 „historyczne `:68-78`” → `:68-108`, sala 6 w `:109-121`.
- **Krok 2:** `JOIN` → powinien być `LEFT JOIN` z nullable `time_zone`. Brak uwagi, że `[Authorize]` nie może trafić na `RoomsController.cs:10`. Brak obsługi nieznanej strefy.
- **2.6 lista zmian** pomija `README.md:109`, `context/foundation/zlote-reguly.md`, `rezerwo-e2e/README.md`, `rooms-ci.yml` i `definicje.md:3`.
- **AC7 / 2.6:** „test e2e przechodzi” / „uruchomić dla potwierdzenia” wymaga ręcznie uruchomionego API, bo CI tego nie sprawdza.
- **D2** pomija fixture e2e `occupancy-response.ts` i inne definicje tygodnia (§3).
- **2.8 (b):** niemożliwość rezerwacji pn 00:00–06:00 to cecha danych (`opens_at`), nie reguła.
- **K5** opisuje tylko stronę API; plan nie zauważa, że raport parsuje czasy, więc wyniki mogą się różnić dla danych z `T`.
- **Potwierdzone:**
  - `api-rooms.spec.ts:14` (dokładny zbiór kluczy dla pracownika);
  - użytkownicy seeda 1/7/8/9 i nieaktywna sala 6;
  - `web/` bez zmian;
  - wartości oczekiwane T3/T4;
  - okna Warszawy i Lizbony;
  - 167/169 h przy DST.

## 8. Decyzje do podjęcia przed implementacją

1. **D1** — dostęp do licznika (plan rekomenduje A).
2. **D2** — nazwa pola, z uwzględnieniem semantyki od północy przypisanej do `bookings_in_week` w `definicje.md` i w fixture e2e.
3. **D3 (nowa)** — zachowanie `GET /rooms` przy błędnej strefie biura: pominąć licznik, `null` czy 500.
4. **D4 (nowa)** — `definicje.md:3`: wyjątek lub zmiana teraz, czy zapisana świadoma niezgodność do story zgodności.
5. **D5 (nowa)** — czy dodać projekt `api` z e2e do CI w ramach REZ-101, czy zapisać ręczną weryfikację.

## 9. Niezweryfikowane

- Zachowanie `FinanceWeek.Bounds` w czasie wykonania (plan: dekompilacja; agent app: tylko nazwy symboli w DLL).
- Format zapisu `DateTime` przez `Microsoft.Data.Sqlite` i skutki parametru `DateTimeOffset` (K5) — z lektury kodu.
- Kompilacja testów z Dapperem przechodzącym tranzytywnie.
- Czy `index.test.ts:19-21` w `web/` jest obecnie czerwony.
- Czy anonimowe `GET /rooms` zwraca 200 (z lektury `DevAuthenticationHandler` i braku `[Authorize]`).
- Strefa i system runnera CI (`ubuntu-latest`, najpewniej UTC) oraz dostępność tzdata.
- Treść OpenWiki (`finance-week`) — przyjęta za planem.
