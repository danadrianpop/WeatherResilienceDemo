# WeatherResilienceDemo — plan de implementare și învățare

Actualizat: 13 decembrie 2026. Documentul se adaptează după fiecare etapă.

## Obiectiv și decizii

Construim un PoC local ASP.NET Core Web API cu controllere pe .NET 11, cu frontend HTML/CSS/JavaScript în același proiect. OpenWeather este furnizorul A (inițial și rezervă), WeatherAPI.com este B (integrarea nouă). Folosim Polly explicit pentru Retry, Timeout, Circuit Breaker și Fallback și Microsoft Feature Management pentru flag simplu, Percentage și Targeting.

Lucrăm incremental: fiecare etapă are un rezultat verificabil, explicații și învățăminte. Modul Simulated este independent de chei și internet. Modul Live apelează serviciile reale. Aplicația este un laborator local, fără bază de date, autentificare reală, cloud sau deploy.

**Regula de limbă:** interfața, mesajele API și de diagnostic, README-ul, documentația, scripturile, comentariile și identificatorii din cod sunt în limba engleză. Singura excepție este acest fișier `PLAN.md`, care rămâne în română. Numerele și datele din interfață folosesc cultura `en-GB`. Regula se aplică și modificărilor viitoare.

## Urmărirea etapelor

Statusuri: Neîncepută / În lucru / Finalizată / Blocată.

| Etapă | Status | Rezultat și criteriu de finalizare |
| --- | --- | --- |
| 0. Punctul de pornire | Finalizată | Proiectul a pornit ca Minimal API pe net11.0, cu „Hello World”. SDK și Visual Studio sunt disponibile. |
| 1. Configurație și structură | Finalizată | Build fără erori/avertismente; chei în User Secrets; teste pentru absența cheilor în răspunsuri și loguri. |
| 2. Integrările meteo | Finalizată | Maparea și conversiile testate; OpenWeather și WeatherAPI.com au răspuns direct cu HTTP 200 în Live. |
| 3. Simulator și observabilitate | Finalizată | Cinci scenarii locale, comparație fără/cu Polly, diagnostic și contoare izolate pe cerere. |
| 4. Feature Management | Finalizată | Exemple Boolean/Percentage/Targeting; teste pentru selecție, grupuri și reload real al fișierului JSON. |
| 5. Polly | Finalizată | Retry, Retry-After, timeout per încercare/total, circuit și recuperare, fallback, anulare și izolare testate. |
| 6. Interfață web | Finalizată | Verificare Chrome desktop/mobil, scenarii interactive, lot de 20 și anulare; fără erori JS sau overflow orizontal. |
| 7. Teste, documentare și pregătirea prezentării | Finalizată | 35 teste trecute; README, LEARNINGS, DEMO și raport de verificare. Prezentarea efectivă rămâne de susținut. |

## Etape explicate

### 1. Pregătirea proiectului

Separăm endpoint-urile, contractele, adaptoarele furnizorilor, orchestrarea și strategiile în același proiect. Folosim HttpClientFactory, Polly.Extensions și Microsoft.FeatureManagement.AspNetCore. Înregistrăm User Secrets fără a salva cheile în cod sau în documentație. Suprimăm logurile automate ale clienților HTTP care ar putea conține query string-ul cu cheia.

Învățăm configurarea ASP.NET Core, Dependency Injection și diferența dintre setări publice și secrete locale. Gata când aplicația pornește și arată doar prezența, nu valoarea cheilor.

### 2. Furnizorii și modelul comun

Implementăm IWeatherProvider și două adaptoare, cu suport pentru anulare. Normalizăm temperatura în °C, umiditatea în %, vântul în km/h și momentul datelor în UTC. Folosim București, Cluj-Napoca și Iași cu coordonate predefinite. Nu presupunem că furnizorii întorc valori identice.

Învățăm HTTP, deserializare și contracte externe. Gata când fixtures JSON validează maparea ambilor furnizori; validarea Live este înregistrată separat.

### 3. Simulatorul

Modurile sunt Live și Simulated. Simulatorul oferă Healthy, Transient (B eșuează de două ori, apoi reușește), Slow (B întârzie trei secunde), Unavailable (B indisponibil), BothUnavailable. Erorile sunt 503 simulate înaintea oricărui apel extern. Numărul de încercări este local cererii, iar starea circuitelor este comună doar aceluiași furnizor și mod.

Învățăm diferența dintre cererea logică și încercările HTTP. Observăm comportamentul inițial și îl comparăm cu rezultatul protejat de Polly.

### 4. Feature flags

`NewProviderV2`: false selectează A, true selectează B. `EnableFallbackProvider`: permite/oprește fallback-ul B → A. Ambele sunt evaluate o singură dată înaintea execuției.

Demonstrăm succesiv flag simplu, Percentage 10% și Targeting. Configurația finală: BetaTesters 100%, restul utilizatorilor 10%. Ana este BetaTester, Vizitator nu aparține grupului. Identitățile sunt demonstrative și nu reprezintă autentificare. Filtrele Percentage și Targeting se folosesc alternativ, nu simultan. `featureflags.json` are reload activ; parametrii Polly pot necesita restart.

Învățăm diferența dintre selecția aleatorie la evaluare și selecția consecventă după identitate. Gata când următoarea cerere reflectă schimbarea JSON fără restart și arată decizia efectiv folosită.

### 5. Strategiile Polly

Introducem pe rând Retry, Timeout, Circuit Breaker și Fallback. Pentru fiecare furnizor și mod reutilizăm un pipeline: Circuit Breaker exterior → Retry → Timeout per încercare. Circuitul numără operații logice după retry-uri. Fallback este exterior operației B și apelează pipeline-ul A, fără recursie. Un timeout total învelește întregul flux.

Valori demo: două reîncercări; backoff exponențial de la 250 ms cu jitter; timeout per încercare două secunde; circuit la minimum trei operații cu rată de eșec 100% într-o fereastră de 30 secunde; pauză zece secunde; buget total 20 secunde.

Gestionăm erori de rețea, timeout-uri proprii, HTTP 408, 429, 500, 502, 503, 504. Respectăm Retry-After în limita bugetului total. Nu reîncercăm și nu facem fallback pentru chei/configurație invalide, input invalid sau anularea utilizatorului. Circuitul nu confundă fallback-ul reușit cu un succes al lui B.

Gata când vedem retry cu recuperare, timeout, Closed → Open → HalfOpen → Closed și fallback activ/inactiv. Pipeline-urile Live și Simulated sunt izolate.

### 6. Interfața

O singură pagină: oraș, utilizator, Live/Simulated, scenariu și opțiune demonstrativă cu/fără Polly. Rezultatul include furnizorul selectat și final, datele meteo, flag-uri, durata, numărul de încercări, circuite și cronologia cererii. Evenimentele sunt afișate după încheiere, fără streaming. Loturile de cereri pentru Percentage sunt limitate la modul simulat. Controalele demonstrative sunt pentru Development.

Contractele minime: GET /api/cities; GET /api/weather; endpoint local pentru starea circuitelor și identitățile demo. HTTP 400 pentru input invalid, 504 pentru lipsa unui răspuns la timp, 503 pentru indisponibilitate/configurație Live lipsă. Răspunsurile de eroare includ diagnostic sigur, nu chei sau stack traces.

### 7. Verificare și knowledge sharing

Testele xUnit nu cer chei sau internet. Verificăm maparea ambilor furnizori, validarea, booleeni, Percentage 0/100, Targeting, retry, timeout, circuit și recuperare, fallback activ/inactiv, eșecul ambilor furnizori, anularea și izolarea stării. Testăm schimbarea JSON și absența cheilor din răspunsuri. Apelurile Live și interfața se verifică separat.

Documentăm în README pornirea și scenariile; în learnings rezultatele, limitările și aplicațiile în proiect; într-un ghid demo ordinea prezentării de 10–15 minute.

## Jurnal de decizii și rezultate

- 2026-11-15: plan aprobat pentru implementare; păstrăm proiectul existent și .NET 11. Folosim JSON local și bază practică de Feature Management.
- 2026-11-15: folosim Polly.Extensions explicit, pentru a explica ordinea și efectul strategiilor, fără încă un handler automat de reziliență.
- 2026-11-15: comparația fără/cu Polly și starea circuitelor sunt disponibile doar în Development; simularea este izolată de apelurile reale.
- 2026-11-15: dependențe fixate: Polly.Extensions 8.9.1 și Microsoft.FeatureManagement.AspNetCore 4.8.0. Testele folosesc xUnit și FakeTimeProvider.
- 2026-11-15: 35 teste automate trecute; verificare Chrome desktop (1440 px) și mobil (390 px) trecută. Scripturile opționale de verificare sunt în `scripts`.
- 2026-11-15: cheile au fost configurate în User Secrets și ambii furnizori au răspuns HTTP 200 direct. Verificarea Live a restaurat configurația originală de Targeting.
- 2026-11-15: `dotnet run` pe SDK 11 necesită separatorul `--` înainte de `--environment Development`; comanda documentată a fost verificată. Profilele Visual Studio existente au deja Development și deschid browserul.
- 2026-11-15: implementarea și materialele sunt pregătite. Observațiile personale, aplicațiile specifice proiectului echipei și sesiunea efectivă de knowledge sharing nu sunt declarate realizate în avans.
- 2026-11-15: prima revizie cerută de utilizator — tot proiectul trece în engleză: interfață, mesaje backend, README, ghiduri, scripturi și comentarii. Numai `PLAN.md` rămâne în română; verificările de browser sunt adaptate etichetelor în engleză.
- 2026-11-15: revizia de limbă verificată — toate cele 35 de teste trec, verificarea Chrome desktop/mobil trece, iar capturile au fost inspectate. Căutarea textelor românești în surse și documentație nu mai identifică apariții în afara acestui plan. Instanța temporară de test a fost oprită pentru a permite rebuild-ul în Visual Studio.
- 2026-12-13 — Am mutat rutele din `Program.cs` în `WeatherController` și `DemoController`. Păstrăm URL-urile, validarea și codurile HTTP. Configurăm serializarea JSON în MVC pentru a păstra valorile enum ca șiruri camelCase. Ruta demo este înregistrată doar în Development. `WeatherService` continuă să evalueze flag-urile și să ruleze strategiile Polly.
- 2026-12-13 — Au trecut toate cele 36 de teste ale soluției. Am adăugat o verificare pentru răspunsul JSON al catalogului de orașe și am verificat explicit formatul valorilor enum folosite de interfață. Testul pentru Production confirmă răspunsul `404` la ruta demo.
- 2026-12-13 — Am mutat verificarea `IsDevelopment()` în acțiunea din `DemoController` și am eliminat providerul care excludea controllerul la pornire. Ruta `GET /api/demo/state` rămâne înregistrată în toate mediile. Acțiunea livrează datele demo în Development și răspunde cu HTTP `404` în celelalte medii.
- 2026-12-13 — Toate cele 36 de teste au trecut după simplificare. Testele confirmă că acțiunea livrează starea demo în Development și răspunde cu `404` în Production.

## Următorul pas de învățare

Parcurgem împreună etapa 2: `IWeatherProvider`, clienții HTTP și conversia răspunsurilor. Continuăm cu experimentele din `docs/DEMO.md`, completăm observațiile din `docs/LEARNINGS.md` și alegem aplicațiile concrete în proiectul vostru. Rezultatele verificărilor sunt în `docs/VALIDATION.md`.

## Extensii

Am adăugat un exemplu `Microsoft.TimeWindow` pentru `NewProviderV2`. README-ul explică modul de testare înainte, în timpul și după interval.

Variantele, filtrul personalizat, hedging-ul, limitarea concurenței, cache-ul și Azure App Configuration rămân extensii ulterioare.

După fiecare etapă actualizăm statusul, dovezile, învățămintele și următorul pas. Schimbările de scop se înregistrează aici, cu motiv și impact.
