# NEO Watch — plan mikroaplikacji .NET

[README.md](README.md) i [MODULE-API.md](MODULE-API.md) opisują wdrożone wydanie v4. Plan poniżej zachowuje wstępne nazwy i założenia.

**Moduł jest jednostką zmiany, a cała aplikacja jednostką wydania i gotowości.** Zwykła zmiana implementacji wymaga tylko kodu jednego modułu, jego testów i publicznych kontraktów bezpośrednich zależności. Wspólny start, diagnostykę i wycofanie wersji opisuje [protokół uruchamiania](STARTUP.md).

Użytkownik wybiera tydzień, ogląda zbliżenia planetoid do Ziemi i sprawdza szczegóły wybranego przelotu. Aplikacja działa lokalnie i zachowuje ostatni udany odczyt po utracie połączenia z NASA.

## Struktura rozwiązania

[Specyfikacja publicznego API modułów](MODULE-API.md) opisuje generyki, manifesty i minimalny kontekst dla LLM. Poniższe nazwy RequestAsync i PublishAsync opisują mechanikę Core. Kod modułów korzysta z typowanych interfejsów ograniczonych do operacji zadeklarowanych w manifeście.

Jedna solucja NEO.Watch.sln składa aplikację z osobnych projektów .csproj. Każdy katalog poniżej platform/ i modules/ jest kandydatem na osobne repozytorium. Na początku wystarczą zwykłe katalogi. Po wydzieleniu repozytoriów główny projekt przypina ich commity jako równorzędne submoduły Git. Wspólne zależności występują tylko raz.

| Projekt | Odpowiedzialność | Referencje wewnętrzne |
|---|---|---|
| platform/Abstractions | IApplicationModule, IMessageBus, IRequest<TReply>, IEvent, interfejsy handlerów | brak |
| platform/Contracts | Wersjonowane komunikaty i DTO NEO | Abstractions |
| platform/Core | Uruchamianie i zatrzymywanie modułów, rejestr handlerów, transport w pamięci, diagnostyka | Abstractions |
| modules/NasaGateway | HTTPS, klucz API, mapowanie odpowiedzi NASA na DTO | Abstractions, Contracts |
| modules/Catalog | Synchronizacja, lokalna baza SQLite, odczyt przelotów | Abstractions, Contracts |
| modules/Dashboard | ASP.NET Core, API dla przeglądarki, wykres i szczegóły | Abstractions, Contracts |
| hosts/AppHost | Wybór modułów, konfiguracja transportu i wstrzykiwanie zależności | Core, Abstractions i wybrane moduły |

Moduły implementują IApplicationModule. Host wiąże ich zadeklarowane operacje z IMessageBus. Żaden moduł nie odwołuje się do implementacji innego modułu ani nie czyta jego tabel. Core pozostaje niezależny od NASA. Test architektury pilnuje kierunku referencji.

## Wymiana danych

RequestAsync służy do poleceń i zapytań z odpowiedzią. Dla każdego typu istnieje jeden handler. PublishAsync rozsyła zdarzenie do zera lub wielu subskrybentów. Nadawca zna typ komunikatu, a Core wybiera odbiorców na podstawie rejestracji.

| Komunikat v1 | Nadawca → odbiorca | Wynik |
|---|---|---|
| GetApproaches(from, to) | Dashboard → Catalog | Lista przelotów, czas ostatniej synchronizacji i pokrycie zakresu |
| RefreshApproaches(from, to) | Dashboard → Catalog | Liczba zmian i czas zapisu lub błąd |
| FetchEarthApproaches(from, to) | Catalog → NasaGateway | Znormalizowana lista przelotów |
| ApproachesChanged(from, to, revision) | Catalog → Dashboard i przyszli subskrybenci | Powiadomienie po zatwierdzeniu zmian |

1. Przeglądarka pobiera dane przez HTTP z Dashboard. Catalog odpowiada z SQLite. Rozróżniamy brak synchronizacji i poprawnie pobrany pusty zakres.
2. Po kliknięciu „Odśwież” Dashboard wysyła RefreshApproaches. Catalog wywołuje FetchEarthApproaches przed otwarciem transakcji. Gateway pobiera [NASA NeoWs Feed](https://api.nasa.gov/) dla wybranych dat UTC i wybiera zbliżenia do Ziemi.
3. Catalog atomowo zastępuje dane za kompletnie pobrany zakres i zapisuje czas synchronizacji. Jeden obiekt może mieć wiele przelotów. W obrębie importu rozróżniamy je po identyfikatorze NASA i czasie zbliżenia UTC. Powtórzenie importu nie tworzy duplikatów. Niepełna lub błędna odpowiedź pozostawia poprzedni stan.
4. Po zmianie danych Catalog publikuje ApproachesChanged. Dashboard wysyła przez SSE informację o nowej rewizji do otwartych kart. Karta ponawia GET, jeśli zakresy się przecinają. Po ponownym połączeniu również pobiera aktualny stan. Błąd powiadomienia nie cofa zapisu.

## Transport i awarie

- MVP uruchamia wszystkie moduły w AppHost. Core wywołuje asynchroniczne handlery w pamięci. Przekazujemy niemutowalne DTO. Nie blokujemy kolejki na czas oczekiwania na zagnieżdżone zapytanie.
- W drugim etapie przenosimy NasaGateway do ModuleHost.exe. Oba hosty łączą się z Broker.exe przez dwukierunkowe Named Pipes na Windows. Handler i kontrakt pozostają te same. Broker zna trasy i subskrypcje, a treść wiadomości pozostawia modułom.
- Przy połączeniu host zgłasza obsługiwane typy i wersje. Ramka zawiera długość i JSON z type, version, messageId, correlationId, replyToMessageId, deadlineUtc i payload. Odpowiedź wskazuje konkretne żądanie, a correlationId łączy cały przebieg od kliknięcia do NASA. Ustalamy limit ramki i długości kolejek.
- Brak odbiorcy, nieobsługiwana wersja, przeciążenie i timeout dają jawne błędy. Po rozłączeniu host ponawia rejestrację. Utrata Gateway blokuje nowe operacje całej aplikacji. Przy sprawnym Gateway i awarii zewnętrznego API NASA można czytać ostatni zapis. Zdarzenia mogą zginąć po restarcie, dlatego Dashboard odtwarza widok z Catalog. Klucz NASA pozostaje w konfiguracji Gateway.

## Frontend

Główny widok to wykres punktowy. Oś X pokazuje czas zbliżenia UTC, oś Y minimalną odległość w km lub wielokrotnościach średniej odległości Ziemia–Księżyc. Linia 1 LD ułatwia porównanie. Kliknięcie punktu zaznacza wiersz tabeli i pokazuje nazwę, zakres szacowanej średnicy, prędkość względną i dystans. Wykres przedstawia osobne przeloty, bez interpolowania orbit i oceniania prawdopodobieństwa kolizji.

## Kolejność i kryteria odbioru

1. **Szkielet** — AppHost uruchamia trzy moduły z przykładowym źródłem danych. Testy obejmują odpowiedź, dwóch subskrybentów, brak handlera i anulowanie.
   Testy startu i utraty gotowości z [STARTUP.md](STARTUP.md) obowiązują już w pierwszym etapie.
2. **Widok i katalog** — użytkownik odświeża tydzień, wybiera punkt i po restarcie widzi te same dane. Test obejmuje dwa przeloty jednego obiektu, pusty tydzień i ponowny import.
3. **NASA** — podmieniamy źródło na NeoWs. Testujemy mapowanie zapisanej odpowiedzi, limit HTTP 429 i niedostępność sieci. Dwie otwarte karty widzą aktualizację po jednym imporcie.
4. **IPC** — uruchamiamy ten sam zestaw testów kontraktów w pamięci i przez broker. Zatrzymanie procesu Gateway podczas importu kończy żądanie błędem w wyznaczonym czasie. Po restarcie kolejne odświeżenie działa.
5. **Rozszerzenie** — moduł Watchlist subskrybuje ApproachesChanged i odpytuje Catalog o obserwowane obiekty. Dodanie go wymaga zmiany kompozycji hosta bez zmian w Gateway ani Catalog.
