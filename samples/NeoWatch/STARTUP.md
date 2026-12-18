# Wspólny start i diagnostyka NEO Watch

Bieżąca wersja sprawdza skład kompozycji, zgodność kontraktów przy budowaniu, schemat SQLite, zapis i dostępność wymaganych procesów. Plik [public/release.json](public/release.json) opisuje moduły i biblioteki kontraktów. Pełny lock z sumami plików i automatyczny rollback pozostają planem. Aktualne polecenia zawiera [README.md](README.md).

## Granice pracy i wydania

Autor zmienia jeden AppModule. Wystarczają mu własny kod, testy, SDK i publiczne opisy używanych operacji. Szablon testowy podstawia klientów i rejestruje publikacje. Zmiana prywatnej implementacji nie wymaga edycji manifestu wydania. Zmiana publicznego kontraktu wymaga sprawdzenia jego konsumentów na podstawie indeksu manifestów.

CI składa jedno wersjonowane wydanie. Generuje plik release.lock.json z identyfikatorem wydania, pełną listą oczekiwanych modułów, ich wersjami, skrótami artefaktów i manifestów oraz przypisaniem do procesów. Każdy moduł musi być w wydaniu. Do obsługi ruchu potrzebna jest gotowość modułów wymaganych. Lista powstaje z deklaracji kompozycji w repozytorium głównym. Samo wykrywanie obecnych DLL przeoczyłoby brakujący moduł. W wariancie IPC procesy wywołują się bezpośrednio, a host nadzoruje ich gotowość.

Instalator przygotowuje całe wydanie obok poprzedniego, sprawdza pakiet i przełącza wersję jako całość. Jeśli nowa wersja nie wystartuje w limicie czasu, zatrzymuje jej procesy i przywraca poprzedni komplet, o ile schemat danych pozostaje zgodny. Migracje niezgodne wstecz wymagają przetestowanego odtworzenia danych przed cofnięciem wersji.

## Start i utrata gotowości

1. AppHost uruchamia własny endpoint diagnostyczny niezależny od Dashboard. Domyślnie odrzuca ruch biznesowy. Sprawdza skład wydania, wersje, skróty, konfigurację, rejestracje i zgodność kontraktów. Błąd stały zatrzymuje start z kodem błędu i raportem.
2. Host inicjalizuje moduły i rejestruje trasy. W IPC każdy proces potwierdza identyfikator wydania i instancji. Dozwolone są komunikaty sterujące i testy połączeń. Zadania okresowe, obsługa żądań użytkownika i przetwarzanie zdarzeń czekają.
3. Core wykonuje jednorazowe testy startowe i pierwszą serię testów gotowości. Każdy moduł sprawdza własne zasoby. Catalog kontroluje schemat SQLite przy starcie i dostępność bazy w trakcie pracy. Host sprawdza trasy i łączność. Moduły nie pytają siebie nawzajem o globalne /readyz, co zapobiega cyklom oczekiwania.
4. AppHost otwiera ruch dopiero po uzyskaniu aktualnych pozytywnych wyników dla wszystkich wymaganych modułów. Brak wyniku, wyjątek, przekroczenie czasu lub przeterminowany raport oznaczają brak gotowości. Przykładowe parametry do testów to 60 s na start, 2 s na test, pomiar co 5 s i ważność wyniku 15 s.
5. Po wykryciu utraty modułu host zamyka przyjmowanie nowych operacji, w tym zadań w tle. Nowe żądania dostają HTTP 503 lub unavailable. Trwające operacje mają ograniczony czas na zakończenie, potem otrzymują anulowanie. Nie ponawiamy automatycznie zapisów o nieznanym wyniku.
6. W IPC procesy przyjmują pracę tylko z aktualnym, czasowym zezwoleniem AppHost. Rozłączenie lub wygaśnięcie zezwolenia zatrzymuje nowe zadania lokalne. Po ponownej rejestracji wymagane są świeże wyniki i ponowne otwarcie ruchu. Spóźnione raporty poprzedniej instancji są odrzucane. Wykrycie awarii bez jawnego rozłączenia wymaga czasu.

## API dla autora modułu

Proponowane interfejsy w Abstractions. Atrybuty StartupCheck i ReadinessCheck wiążą implementację z publicznym identyfikatorem w [manifeście](MODULE-API.md). Core zapewnia harmonogram, limity, pomiar czasu i raportowanie.

```csharp
public readonly record struct CheckResult(bool Passed, string Code);

public interface IStartupCheck
{
    Task<CheckResult> CheckAsync(CancellationToken ct);
}

public interface IReadinessCheck
{
    Task<CheckResult> CheckAsync(CancellationToken ct);
}
```

Testy są powtarzalne, bez skutków ubocznych. Migracja bazy należy do inicjalizacji. Core sam kontroluje rejestrację i obecność każdego modułu, również gdy autor nie dodaje własnych testów.

## Diagnostyka hosta

| GET | HTTP 200 | HTTP 503 |
|---|---|---|
| /livez | Pętla nadzoru hosta działa | Nadzór przestał odpowiadać w limicie, jeśli serwer nadal może odpowiedzieć |
| /startupz | Bieżące uruchomienie przeszło pierwszy pełny start | Start jeszcze się nie powiódł |
| /readyz | Host przyjmuje pracę | Start, awaria wymaganego elementu lub zatrzymywanie |
| /healthz | Gotowość z krótkim podsumowaniem | Brak gotowości z kodem przyczyny |

Endpointy odczytują ostatni stan z pamięci. Szczegóły pod /healthz/modules są dostępne lokalnie dla operatora z autoryzacją. Raport obejmuje releaseId, moduł, wersję, instancję, checkId, kod, czas pomiaru, wiek wyniku i czas trwania. Bez sekretów, surowych wyjątków i treści wiadomości. Przykład po awarii SQLite po udanym starcie

```json
{
  "releaseId": "neo-1.0.0",
  "ready": false,
  "failures": [
    { "module": "neo.catalog", "checkId": "catalog.storage", "code": "storage_unavailable" }
  ]
}
```

Założenie MVP obejmuje wszystkie własne moduły. Awaria zewnętrznego API NASA przy działającym Gateway powoduje ostrzeżenie o nieaktualnych danych i błąd odświeżania. Nie odpytujemy NASA przy każdej sondzie. Jeśli wymagamy aktualnych danych do działania produktu, dodajemy do kompozycji wymagany test wieku i pokrycia danych.

## Testy odbioru

| Scenariusz | Oczekiwany wynik |
|---|---|
| Zmiana prywatnej logiki Catalog | Test modułu działa bez źródeł innych modułów. CI sprawdza pełną kompozycję. |
| Brak DLL lub zła wersja kontraktu | Brak ruchu od początku, raport wskazuje oczekiwany element. |
| Ostatni moduł inicjalizuje się wolno | /livez zwraca 200, /startupz i /readyz zwracają 503. Licznik wykonanych zadań wynosi zero. |
| Utrata SQLite po starcie | /livez i /startupz pozostają 200, /readyz i /healthz zwracają 503. Nowy odczyt oraz zadanie okresowe są zablokowane. |
| Stary raport po restarcie Gateway | Ruch pozostaje zamknięty do pełnej walidacji nowej instancji. |
| NASA odpowiada 429 | Lokalne dane dostępne z czasem ostatniej synchronizacji. |
| Utrata AppHost | Procesy IPC wstrzymują pracę po rozłączeniu lub wygaśnięciu zezwolenia. |
