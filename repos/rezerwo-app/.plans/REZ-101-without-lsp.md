# REZ-101: Tygodniowa liczba rezerwacji sal (wersja zweryfikowana bez LSP)

Status: plan zweryfikowany na podstawie kodu, bez LSP
Oryginał: `.plans/REZ-101.md` (bez zmian)

Weryfikacja polegała na czytaniu kodu źródłowego, migracji, testów i sąsiednich projektów. Nie użyłem LSP ani dekompilacji. Nie budowałem projektu, bo lokalnie nie ma SDK .NET. Twierdzenia, których nie da się potwierdzić bez kompilacji, mają oznaczenie **[niezweryfikowane]**.

## Wynik weryfikacji kroków oryginalnego planu

| Krok oryginału | Ocena | Dowód w kodzie |
|---|---|---|
| 1. `TimeProvider` w `RoomsController` | Poprawny | `TimeProvider` jest singletonem (`Program.cs:10`). `ApiFactory` podmienia go na `FakeTimeProvider`. Kontroler dziś go nie przyjmuje (`RoomsController.cs:11`). |
| 2. Granice wyznaczane lokalnie i przeliczane osobno na UTC | Poprawny, ale niepełny | Plan nie mówi, skąd wziąć strefę biura. `RoomRow` (`RoomsController.cs:81`) nie ma `time_zone`, a zapytanie nie łączy tabeli `offices`. |
| 3. `ConvertTimeToUtc` dla każdej granicy | Poprawny | Tak samo działa `OccupancyWindow.ForOffice` (`Rooms/OccupancyWindow.cs:11`). |
| 4. Bez `FinanceWeek.LocalDay` i `FollowingMidnightUtc` | Poprawny | Wynik `LocalDay` trafia do `FollowingMidnightUtc` (`RoomsController.cs:61-62`), czyli nie jest chwilą w UTC. Obie metody liczą od północy. |
| 5. Warunek `starts_at_utc >= start AND < end` | Poprawny warunek, brak zastrzeżenia o formacie | `starts_at_utc` to `TEXT` (`001_init.up.sql`), a porównanie jest tekstowe. Szczegóły w punkcie „Format znaczników czasu”. |
| 6. Zero dla sal bez rezerwacji | Poprawny | Lista sal pochodzi z `rooms`. Liczniki trzeba dołączyć z domyślnym zerem. |
| 7. `Room` używany tylko przez `GET /rooms` | Poprawny dla API, **błędny dla kontraktu** | W API `Room` występuje tylko w `RoomsController.List`. Test e2e `rezerwo-e2e/tests/api-rooms.spec.ts` sprawdza jednak **dokładny zestaw kluczy** sali, więc nowe pole go wywróci. |
| AC: `Clock.AdjustTime` na chwilę wcześniejszą | Poprawny kierunek | `FakeTimeProvider.SetUtcNow` nie pozwala cofać czasu, a `AdjustTime` pozwala. Pakiet `Microsoft.Extensions.TimeProvider.Testing` jest w wersji 9.10.0. **[niezweryfikowane]** Istnienia `AdjustTime` w tej wersji nie sprawdziłem kompilacją. |
| AC: rezerwacje na granicach tygodnia | **Niewykonalne przez API** | Granica to 06:00 czasu lokalnego, a `BookingService` odrzuca start przed 08:00 (`outside_office_hours`, `BookingService.cs:40-44`). Rezerwacje graniczne trzeba wstawić bezpośrednio SQL-em. |
| AC: odizolowane dane i dokładne liczniki | Niepełne | Dane startowe powstają przy starcie hosta z czasem zegara (`Program.cs:34`, `SqliteExtensions.cs`) i dodają 20 rezerwacji w bieżącym tygodniu Warszawy. |

## Zakres

Zwracaj `weekly_booking_count` jako liczbę całkowitą dla każdej sali z `GET /rooms`.
Dodaj pole do typu `Room`, którego używa tylko ta trasa.
Zachowaj aktywne sale bez pasujących rezerwacji i zwracaj dla nich zero.
Zachowaj filtr biura (`officeId`) i filtr wyposażenia (`equipment`, bez rozróżniania wielkości liter).
Nie zmieniaj odpowiedzi administracyjnych, `/rooms/{id}/availability` ani innych tras.
Interfejs użytkownika, wykresy i eksporty są poza zakresem.
Zaktualizuj test kontraktu w `rezerwo-e2e`, bo kontrakt `GET /rooms` zmienia się celowo.

## Reguła tygodnia

Źródło: OpenWiki, wiki `workshop`, strona `openwiki/week-policy.md`, sekcja `finance-week` („Finance week”).

- Tydzień biura zaczyna się w poniedziałek o 06:00 czasu lokalnego (włącznie).
- Kończy się przed 06:00 czasu lokalnego w następny poniedziałek (wyłącznie).
- Strefę bierz osobno dla każdego biura z `offices.time_zone`.
- Potwierdzone rezerwacje liczy się według czasu rozpoczęcia (`starts_at_utc`).

## Kroki implementacji

1. **Helper granic tygodnia.** Dodaj czystą funkcję statyczną, np. `OfficeWeek.ForOffice(DateTimeOffset now, TimeZoneInfo zone)` w `Rooms/OfficeWeek.cs`, wzorowaną na `OccupancyWindow.ForOffice`:
   - `local = TimeZoneInfo.ConvertTime(now, zone).DateTime`
   - `shifted = local.AddHours(-6)`, dzięki czemu chwila w poniedziałek przed 06:00 trafia do poprzedniego tygodnia
   - `monday = shifted.Date.AddDays(-((7 + (int)shifted.DayOfWeek - (int)DayOfWeek.Monday) % 7))`
   - `startLocal = monday.AddHours(6)`, `endLocal = startLocal.AddDays(7)`
   - zwróć `(TimeZoneInfo.ConvertTimeToUtc(startLocal, zone), TimeZoneInfo.ConvertTimeToUtc(endLocal, zone))`

   Nie dodawaj 7 × 24 h w UTC, bo tydzień ze zmianą czasu trwa 167 albo 169 godzin. Godzina 06:00 nie wypada w luce ani w powtórzeniu przy zmianie czasu w UE, która następuje o 01:00 UTC. `OccupancyWindow` zostaje bez zmian: liczy od 00:00 i jest osobnym pojęciem.
2. **Wstrzyknięcie zegara.** Zmień konstruktor na `RoomsController(Db db, TimeProvider time)` i pobierz `now = time.GetUtcNow()` raz na żądanie.
3. **Strefy biur.** Pobierz `SELECT id, time_zone FROM offices` z warunkiem `@officeId IS NULL OR id=@officeId`. Dla każdego biura wyznacz granice helperem z kroku 1. Strefę rozwiąż przez `TimeZoneInfo.FindSystemTimeZoneById`, jak w `Availability`.
   - Alternatywa: dodaj `o.time_zone` do `RoomRow` przez `JOIN offices`. Dapper mapuje rekord pozycyjny po nazwach i kolejności parametrów konstruktora, więc kolumna musi stać w `SELECT` w tym samym miejscu co parametr rekordu. Wariant z osobnym zapytaniem o biura jest prostszy.
4. **Liczniki.** Dla każdego biura wykonaj zapytanie:
   ```sql
   SELECT b.room_id, COUNT(*) FROM bookings b JOIN rooms r ON r.id = b.room_id
   WHERE r.office_id = @officeId AND b.status = 'confirmed'
     AND b.starts_at_utc >= @start AND b.starts_at_utc < @end
   GROUP BY b.room_id
   ```
   Zbierz wyniki do słownika `room_id → count`.
   - Parametry `@start` i `@end` przekazuj jako `DateTime` w UTC (`.UtcDateTime`), tak jak `Availability` i `BookingService`. Wyjaśnienie w punkcie „Format znaczników czasu”.
   - Warunek dotyczy tylko `starts_at_utc`. Rezerwacja, która zaczęła się przed tygodniem i na niego nachodzi, nie jest liczona.
5. **Lista sal.** Zachowaj obecne zapytanie o sale, czyli `is_active=1` i filtr `officeId`, oraz filtr `equipment` w pamięci z `StringComparer.OrdinalIgnoreCase`. Licznik ustaw jako `counts.GetValueOrDefault(r.id)`, co daje 0 dla sal bez rezerwacji.
6. **Kontrakt.** Dodaj `int weekly_booking_count` jako ostatni parametr rekordu `Room` w `RoomModels.cs`. Kontroler zwraca rekord bez własnych opcji JSON, a istniejące pola są w `snake_case` i serializują się bez zmian, więc nowe pole wyjdzie jako `weekly_booking_count`.
7. **E2E.** W `../rezerwo-e2e/tests/api-rooms.spec.ts` dopisz `"weekly_booking_count"` na końcu oczekiwanej, posortowanej listy kluczy. Pełna lista w kolejności alfabetycznej: `capacity`, `equipment`, `hourly_rate_minor`, `id`, `is_active`, `name`, `office_id`, `weekly_booking_count`. To celowa zmiana kontraktu, nie ukrywanie regresji. `web/packages/api-client` mapuje tylko znane pola i dodatkowe ignoruje, więc nie wymaga zmian.

## Format znaczników czasu

Kolumny `starts_at_utc` i `ends_at_utc` są typu `TEXT`, więc SQLite porównuje je leksykograficznie. Seed i `BookingService` zapisują je jako parametry `DateTime`. **[niezweryfikowane uruchomieniem]** Microsoft.Data.Sqlite zapisuje wtedy format `yyyy-MM-dd HH:mm:ss` ze spacją.

- Granice zapytania przekazuj jako `DateTime` w UTC, nie jako `DateTimeOffset`. Nie polegaj na tym, że `SqliteDateTimeOffsetHandler` w `Db.cs` zamieni wartość: to, czy Dapper użyje handlera dla parametrów `DateTimeOffset`, nie jest potwierdzone.
- W teście nie wstawiaj literałów ISO typu `'2026-11-30T05:00:00Z'`. Litera `T` jest leksykograficznie większa od spacji, więc rezerwacja dokładnie na początku tygodnia zostałaby błędnie odrzucona albo przyjęta. Wstawiaj wartości przez parametry Dappera typu `DateTime` z `DateTimeKind.Utc`.

## Testy

### Testy jednostkowe helpera: `api/tests/Rezerwo.Api.Tests/OfficeWeekTests.cs`

Wzoruj się na `OccupancyWindowTests`. Przypadki:

| Strefa | `now` (UTC) | Oczekiwany początek | Oczekiwany koniec |
|---|---|---|---|
| Warszawa | `2026-11-30T05:30:00Z` (06:30 lokalnie) | `2026-11-30T05:00:00Z` | `2026-12-07T05:00:00Z` |
| Lizbona | `2026-11-30T05:30:00Z` (05:30 lokalnie) | `2026-11-23T06:00:00Z` | `2026-11-30T06:00:00Z` |
| Warszawa, zmiana czasu | dowolna chwila w tygodniu 23–30.03.2026 | `2026-03-23T05:00:00Z` | `2026-03-30T04:00:00Z` (167 h) |
| Lizbona, zmiana czasu | dowolna chwila w tygodniu 23–30.03.2026 | `2026-03-23T06:00:00Z` | `2026-03-30T05:00:00Z` (167 h) |

Dodaj też przypadek graniczny: chwila dokładnie na początku tygodnia należy do bieżącego tygodnia, a sekundę wcześniej do poprzedniego, analogicznie do `Office_local_midnight_rotates_the_bucket`.

Wartości policzyłem z reguły z wiki (Python `zoneinfo`). Wiki ich nie podaje.

### Test HTTP: `api/tests/Rezerwo.Api.Tests/WeeklyRoomCountTests.cs`

1. Utwórz `ApiFactory` i **przed** `CreateClient()` wywołaj `app.Clock.AdjustTime(DateTimeOffset.Parse("2026-11-30T05:30:00Z"))`. Seed uruchamia się przy starcie hosta, a domyślny zegar to `2026-12-01T09:00:00Z`.
2. Po `CreateClient()` pobierz `Db` przez `app.Services.GetRequiredService<Db>()` i wykonaj `DELETE FROM bookings`. Bez tego seed doda po 4 potwierdzone rezerwacje salom 1–5 (Warszawa) w bieżącym tygodniu, bo seed tworzy rezerwacje „nadchodzące” od `now.Date + 1` dnia.
3. Wstaw rezerwacje SQL-em, nie przez `POST /bookings`. API odrzuca start przed 08:00 czasu lokalnego, a granica tygodnia wypada o 06:00. Kolumny wymagane przez schemat: `room_id`, `organizer_id`, `cost_center_id`, `title`, `attendees_count`, `starts_at_utc`, `ends_at_utc`, `status`, `cost_minor`, `created_at_utc`. Proponowane dane:
   - sala 1 (Wisła, Warszawa): potwierdzona `2026-11-30 05:00:00` (początek, liczona), potwierdzona `2026-12-07 05:00:00` (koniec, nieliczona), potwierdzona `2026-11-30 04:30–05:30` (nachodzi na tydzień, nieliczona), anulowana `2026-12-01 09:00:00` (nieliczona); oczekiwany licznik **1**,
   - sala 7 (Tejo, Lizbona): potwierdzona `2026-11-23 06:00:00` (początek, liczona), potwierdzona `2026-11-30 06:00:00` (koniec, nieliczona); oczekiwany licznik **1**,
   - sala 2 (Odra, Warszawa): potwierdzona `2026-11-23 06:00:00`. To początek tygodnia Lizbony, ale w Warszawie poprzedni tydzień, więc oczekiwany licznik **0**. Ten przypadek pokazuje, że każde biuro ma osobne granice,
   - pozostałe aktywne sale: **0**.
4. Odczytuj odpowiedź jako `JsonElement[]` (`GetFromJsonAsync<JsonElement[]>`, jak w `HttpSmokeTests`), bez nowego typu C#. Sprawdzaj pary `id → weekly_booking_count`.
5. Sprawdź dokładne identyfikatory:
   - `GET /rooms`: sale `1, 2, 3, 4, 5, 7, 8, 9`. Sala 6 (Bzura) jest nieaktywna.
   - `GET /rooms?officeId=2`: sale `7, 8, 9` z licznikami `1, 0, 0`.
   - `GET /rooms?equipment=TABLICA`: sale `1, 2, 3, 8` z licznikami `1, 0, 0, 0`.
6. W tym samym teście lub osobnym sprawdź, że odpowiedź `/rooms/{id}/availability` nie zawiera `weekly_booking_count`.

## Lista zmian w plikach

Ścieżki względem `repos/`.

- `rezerwo-app/api/src/Rezerwo.Api/Rooms/OfficeWeek.cs`: nowy helper granic tygodnia biura.
- `rezerwo-app/api/src/Rezerwo.Api/Rooms/RoomsController.cs`: `TimeProvider` w konstruktorze, zapytanie o strefy biur, zapytanie o liczniki, mapowanie `weekly_booking_count`. Akcja `Availability` bez zmian.
- `rezerwo-app/api/src/Rezerwo.Api/Rooms/RoomModels.cs`: `int weekly_booking_count` w `Room`. Pozostałe rekordy bez zmian.
- `rezerwo-app/api/tests/Rezerwo.Api.Tests/OfficeWeekTests.cs`: nowe testy jednostkowe helpera.
- `rezerwo-app/api/tests/Rezerwo.Api.Tests/WeeklyRoomCountTests.cs`: nowy test HTTP.
- `rezerwo-e2e/tests/api-rooms.spec.ts`: nowy klucz w oczekiwanym zestawie pól.

## Kryteria akceptacji

- Granice tygodnia są zgodne z regułą z OpenWiki dla Warszawy i Lizbony, także w tygodniu ze zmianą czasu.
- Rezerwacja potwierdzona na początku tygodnia jest liczona, a na końcu nie.
- Rezerwacja, która zaczęła się przed tygodniem i na niego nachodzi, nie jest liczona.
- Rezerwacja anulowana nie jest liczona.
- Aktywna sala bez pasujących rezerwacji jest na liście z licznikiem 0. Sala nieaktywna nadal nie jest zwracana.
- Filtry `officeId` i `equipment` (bez rozróżniania wielkości liter) działają jak wcześniej.
- Tylko `GET /rooms` zwraca nowe pole. Test e2e kontraktu jest zaktualizowany.
- `./check.sh api` przechodzi, jeśli SDK jest dostępne.

## Ryzyka i otwarte kwestie

- **[niezweryfikowane]** Istnienie `FakeTimeProvider.AdjustTime` w wersji 9.10.0 i dokładny format zapisu `DateTime` przez Microsoft.Data.Sqlite potwierdzi dopiero kompilacja i uruchomienie testów.
- `FinanceWeek.Bounds` z `Rezerwo.Finance.Weeks.dll` ma nieznaną semantykę. Plan jej nie używa.
- Ticket mówi o „bieżącym tygodniu”, a wiki definiuje „Finance week”. Plan przyjmuje, że to ten sam tydzień. Warto to potwierdzić z autorem ticketu.
- `BookingService` liczy minimalne wyprzedzenie ze strefą Warszawy na sztywno (`BookingService.cs:31-36`). To nie dotyczy REZ-101 i jest poza zakresem. Odnotowuję to tylko jako obserwację z weryfikacji.
