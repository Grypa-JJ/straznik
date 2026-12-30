# Strażnik

Mały program dla Windows, który pokazuje, czy zainstalowane aplikacje mają ukryte moduły sprawdzające Twój komputer, i pozwala odciąć taką aplikację od internetu.

*[English summary below](#english)*

## Dlaczego powstał

W grudniu 2026 badacze znaleźli w aplikacji Claude Desktop (Anthropic) zaszyfrowany plik `umber-finch.bin`. Był to moduł sprawdzający komputer, o którym użytkownicy nie zostali wcześniej poinformowani. Strażnik powstał po to, żeby następny taki moduł, w dowolnej aplikacji, dało się zauważyć samemu.

**Co potwierdziło Anthropic** ([oświadczenie](https://support.claude.com/en/articles/19289096-removing-a-fraud-prevention-test-from-claude)):

- Był to test przeciw nadużyciom, prowadzony od 15 do 27 grudnia 2026 na mniej niż 10% kont Free, Pro, Max i Ultra.
- Zbierał między innymi identyfikatory komputera, numery seryjne sprzętu i klucze publiczne TPM (haszowane), dane o podzespołach, stan szyfrowania dysku i antywirusa, informację o VPN lub proxy oraz o zdalnym dostępie.
- Według firmy test nie czytał czatów, dokumentów ani wpisywanego tekstu. Firma przyznała też, że kod był szerszy, niż wymagał tego test.
- Test wyłączono, kod usunięto z aplikacji (wersja stabilna od 20.3155.2), a zebrane dane są usuwane.

**Co ustalili badacze** ([raport LiteLoaderCC](https://github.com/LiteLoaderCC/claude-risk-control-report/blob/main/README.en.md)):

- Klucz do odszyfrowania modułu przychodził z serwera. Po uruchomieniu poza aplikacją moduł wykonał 153 zapytania do systemu i przygotował raport ze 136 polami.
- To pokazuje, co moduł *potrafił*, a nie co wysłano z komputerów prawdziwych użytkowników. Autorzy raportu sami to zaznaczają.

**Czego nie wiadomo:** które konta objął test i jakie dokładnie dane trafiły z nich na serwer.

## Co robi

| Funkcja | Jak działa |
|---|---|
| **Skan aplikacji** | Szuka zaszyfrowanych plików, których zawartości nie da się sprawdzić (także wewnątrz `app.asar`), oraz plików sięgających po wiele rodzajów danych o komputerze. |
| **Obserwowanie** | Po aktualizacji zaznaczonej aplikacji skanuje ją ponownie i powiadamia, jeśli przybyło coś podejrzanego. Działa, dopóki Strażnik jest uruchomiony. |
| **Podgląd na żywo** | Pokazuje, który program czyta identyfikatory komputera z rejestru lub pyta o nie WMI. Wymaga administratora. |
| **Odcięcie od internetu** | Dodaje regułę Zapory Windows dla wybranej aplikacji. Można ją cofnąć jednym przyciskiem. Wymaga administratora. |

Oceny: **zielony** to nic podejrzanego, **żółty** to „warto się przyjrzeć”, **czerwony** to ślad znanego modułu albo zaszyfrowany plik obok kodu, który czyta wiele danych. Żółty nie oznacza zagrożenia: Chrome i Edge też go dostają, bo mają taki kod z normalnych powodów.

Strażnik niczego nigdzie nie wysyła i nie łączy się z siecią. Wyniki zapisuje w folderze `dane` obok programu.

## Czego nie potrafi

- **Nie blokuje samego odczytu danych.** Do tego potrzebny jest sterownik jądra podpisany przez Microsoft. Strażnik wykrywa, ostrzega i odcina od sieci.
- Podgląd na żywo nie widzi bezpośrednich wywołań funkcji Windows (np. `GetSystemFirmwareTable`) ani rozmów z TPM.
- Nie sprawdza kodu, który aplikacja pobiera z serwera dopiero po uruchomieniu.
- Zielony wynik nie jest gwarancją. Moduł ukryty w inny sposób może zostać przeoczony.
- To nie jest antywirus.

**Stan projektu:** wersja 0.1. Skaner jest przetestowany na próbnych modułach i na ponad 20 prawdziwych aplikacjach. Podgląd na żywo i blokada sieci mają na razie tylko testy bez uprawnień administratora. Na oryginalnym pliku `umber-finch.bin` program nie był sprawdzany.

## Instalacja

Potrzebny jest 64-bitowy Windows 10 lub 11. Program buduje się kompilatorem wbudowanym w Windows, bez pobierania czegokolwiek więcej:

```powershell
git clone https://github.com/Grypa-JJ/straznik.git
```

```powershell
powershell -ExecutionPolicy Bypass -File straznik\build.ps1
```

Potem uruchom `Straznik.exe`. Program można też wywołać z wiersza poleceń:

```powershell
.\Straznik.exe --scan "C:\Program Files\Aplikacja" --out raport.txt
```

Kod wyjścia: 0 zielony, 1 żółty, 2 czerwony, 3 błąd. Testy uruchamia `.\Straznik.exe --selftest --out testy.txt`.

## Kto to zrobił

Pomysł: [Grypa-JJ](https://github.com/Grypa-JJ). Kod i opis napisał Claude, czyli model firmy Anthropic, której dotyczy ta sprawa. Warto to wiedzieć przy ocenie projektu; kod jest otwarty, więc można go sprawdzić. Projekt nie jest powiązany z Anthropic ani przez Anthropic zatwierdzony.

Licencja: [MIT](LICENSE).

---

## English

Strażnik ("guard") is a small open-source Windows tool that helps you notice hidden device-inspection modules inside desktop apps.

**Why it exists.** In December 2026, researchers found an encrypted file, `umber-finch.bin`, in Anthropic's Claude Desktop. Anthropic [confirmed](https://support.claude.com/en/articles/19289096-removing-a-fraud-prevention-test-from-claude) it was a fraud prevention test that ran from December 15 to 27 on fewer than 10% of Free, Pro, Max and Ultra accounts. The company says it did not read chats, documents or typed text, acknowledges the code was broader than the test required, and has removed it. [Independent analysis](https://github.com/LiteLoaderCC/claude-risk-control-report/blob/main/README.en.md) counted 153 system queries and a 136-field report in an offline run, which shows what the module could do, not what was collected from real users.

**What it does.** Scans apps for encrypted, uninspectable files (including inside `app.asar`) and for code that reads many kinds of device data; rescans watched apps after updates; shows live which programs read machine identifiers through the registry or WMI (admin); blocks an app's outbound traffic with Windows Firewall rules (admin). It sends nothing anywhere.

**What it cannot do.** It does not block the reads themselves (that needs a signed kernel driver), cannot see direct API or TPM calls, and cannot inspect code downloaded at runtime. A green result is not a guarantee. Version 0.1: live view and firewall blocking have only been tested without admin rights, and the tool has not been run against the original `umber-finch.bin`.

**Build.** Run `build.ps1`; it uses the C# compiler that ships with Windows. The interface is in Polish.

**Authorship.** Idea by Grypa-JJ; code and text written by Claude, a model made by Anthropic, the company this story is about. Not affiliated with or endorsed by Anthropic. MIT licensed.
