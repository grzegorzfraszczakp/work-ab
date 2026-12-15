# REZ-101: Lista zmian w plikach

Ścieżki są podane względem katalogu głównego klonu warsztatowego.

## Zmień `repos/rezerwo-app/api/src/Rezerwo.Api/Rooms/RoomsController.cs`

Wstrzyknij `TimeProvider` do `RoomsController`. Pobierz strefę czasową biura przez projekcję `RoomRow`. Wyznacz granice tygodnia według reguły z OpenWiki (`openwiki/week-policy.md`, sekcja `finance-week`): od poniedziałku 06:00 czasu lokalnego biura włącznie do następnego poniedziałku 06:00 wyłącznie. Przelicz każdą granicę osobno na UTC przez `TimeZoneInfo.ConvertTimeToUtc` i porównaj z `starts_at_utc`. Nie używaj `FinanceWeek.LocalDay` ani `FinanceWeek.FollowingMidnightUtc`: zwracają wartości oparte na północy lokalnej, a `LocalDay` nie zwraca chwili w UTC. Zaktualizuj istniejący typ odpowiedzi `Room` zwracany przez `List`.

## Zmień `repos/rezerwo-app/api/src/Rezerwo.Api/Rooms/RoomModels.cs`

Dodaj `weekly_booking_count` do `Room`. Nie zmieniaj typów używanych przez pozostałe trasy.

## Dodaj `repos/rezerwo-app/api/tests/Rezerwo.Api.Tests/WeeklyRoomCountTests.cs`

Użyj stałego zegara dla Warszawy i Lizbony (propozycja: `2026-11-30T05:30:00Z`; Warszawa jest już w tygodniu od `2026-11-30T05:00:00Z`, Lizbona jeszcze w tygodniu do `2026-11-30T06:00:00Z`). Ustaw zegar przed utworzeniem klienta i odizoluj dane od rezerwacji z seeda. Sprawdź obie granice tygodnia, anulowane rezerwacje, liczniki zerowe i oba filtry sal.
