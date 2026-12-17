# SDK AppModules

## Co otworzyć

1. [Indeks](public/index.json) i CONTEXT.md własnego modułu wskazują dostawców i wymagane operacje. API.md zawiera przykłady, a dependencies.json bezpośrednie zależności.
2. Otwórz tylko potrzebne wersje z public/contracts oraz [abstrakcje](platform/Abstractions/Api.cs) i [SDK](platform/SDK/Module.cs).
3. Zmianę prywatnej implementacji ogranicz do jednej funkcji i jej testu. Folder Catalog/Features grupuje operacje. Infrastructure zawiera SQLite, a Health lokalne kontrole.

## Deklaracja

```csharp
[AppModule("example.watchlist", "1.0.0")]
[Requires<GetApproaches>]
[Subscribes<ApproachesChanged, UpdateWatchlist>]
public sealed class WatchlistModule : AppModule { }

internal sealed class UpdateWatchlist(IClient<GetApproaches, ApproachesResult> catalog)
    : ISubscriber<ApproachesChanged>
{
    public async Task OnAsync(ApproachesChanged change, CancellationToken ct)
    {
        var result = await catalog.SendAsync(new(change.From, change.To), ct);
        if (result.IsComplete)
            Console.WriteLine($"Revision {result.Revision}: {result.Items.Length}");
    }
}
```

Pliki wzorcowe są w [templates/AppModule](templates/AppModule/Module.cs.template). Skopiuj je do modules/Watchlist, usuń końcówki .template i nazwij projekt Watchlist.csproj. Nowy projekt w modules odwołuje się do SDK i wymaganych kontraktów. Dodaj moduł do kompozycji w Program.cs oraz jego id i wersję do application.json. W Configure rejestruj wyłącznie lokalne usługi, kontrole i rozszerzenia. Core automatycznie wiąże poniższe deklaracje.

| Deklaracja | Wymaganie |
|---|---|
| Handles<Q,T,H> | Q implementuje IRequest<T>, H implementuje IHandler<Q,T> |
| Requires<Q> | klient IClient<Q,T> |
| Publishes<E> | IPublisher<E> |
| Subscribes<E,H> | H implementuje ISubscriber<E> |
| StartupCheck<H>, ReadinessCheck<H> | lokalna kontrola o unikalnym identyfikatorze |

Operacje mają jednego dostawcę. Kontener każdego modułu jest odrębny. MOD002 blokuje referencje do Core i innych implementacji, MOD003 sprawdza typowane parametry IClient i IPublisher. Analizator obejmuje kod kompilowany, bez dynamicznych wywołań przez refleksję. Typowane rozszerzenia IModuleEndpoints i IHostedService są podłączane przez hosta. Moduły działają jako singletony, ich stan musi być bezpieczny przy współbieżności.

## Przebieg operacji

Core sprawdza gotowość, zakłada limit czasu z OperationAttribute, uruchamia lokalne IValidator<Q> i IPipelineBehavior<Q,T> oraz handler. ActivitySource i Meter mają nazwę AppModules. Odpowiedzialność za przerwanie pracy po anulowaniu leży też po stronie handlera. Timeout zapisu nie gwarantuje wycofania transakcji. Zdarzenia są publikowane po zatwierdzeniu. Po utracie powiadomienia ponownie odczytaj aktualny stan.

## Wersjonowanie

Wersja modułu i wersja kontraktu są niezależne. Podczas kompilacji AppHost sprawdza obecność i dokładną zgodność rodzaju i schematów operacji zapisanych w platform/Contracts/released.json. Zmiana istniejącego schematu wymaga dodania nowej wersji. Przy pierwszym wydaniu nowej operacji dodaj jej zatwierdzony schemat do rejestru. Nie zastępuj wcześniejszych wpisów. Zmiana semantyki lub jednostek wymaga osobnego przeglądu, nawet przy identycznym JSON.

track@1 ma dwa oryginalne wymagane pola. Starszy endpoint HTTP /api/track nadal udostępnia dodatkowy moonOrbit. Dashboard używa track@2 i orbit@2 przez /api/encounter i /api/trajectory. Wersja 2 rozróżnia Geocentric i Heliocentric, pola positionKm i velocityKmPerSecond oraz generyczne typy wektorów z jednostkami. Stare operacje pozostają adapterami.

## Testy

[ModuleTest](platform/Testing/ModuleTest.cs) tworzy kontener jednego modułu. WithClock podstawia TimeProvider, Mock<Q,T> dostarcza odpowiedź, Observe<E> rejestruje publikacje. Zobacz [testy katalogu i bramki](tests/ModuleTests/Program.cs). Nie potrzebują uruchomionej aplikacji ani Internetu.
