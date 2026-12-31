# Smooth Desktop

Podpisy ikon zajmują szerokość komórki z marginesem 4 jednostek z każdej strony. Po zaznaczeniu pojedynczej ikony długa nazwa rozwija się w pionie.

W trybie Glass zegar korzysta z osobnej warstwy podłączonej do silnika paska. Zaznaczone ikony mają subtelnie przyciemnione, rozmyte tło z tapety. Zaznaczenie jednej ikony rozwija podpis. Siatka wykorzystuje szerokość każdego monitora i omija narożnik zegara.

Motyw pulpitu i jego podglądu można ustawić niezależnie od paska w Smooth Shell.

Ustawienia systemu i ekranu otwierają panel Smooth Shell. Personalizacja pozwala zmieniać również tapetę głównego monitora. Menu pulpitu obsługuje tapety poszczególnych ekranów.

Pulpit na monitorach z tapetą Windows, plikami użytkownika, skrótami publicznymi i zegarem. Kosz jest przesuwalną ikoną systemową. Menu tła i Kosza korzysta ze wspólnej warstwy Glass.

- `Program.cs` tworzy okna WPF na monitorach, śledzi zmiany folderów, obsługuje ikony i menu kontekstowe. Kliknięcie pulpitu zwija wyspy paska bez przejmowania fokusu. Kliknięcie w innej aplikacji zamyka menu pulpitu. Tryb demonstracyjny używa przykładowych danych.
- `Kit` z projektu Smooth Shell dostarcza wygląd, animacje i wspólne preferencje. Pierwsza klatka głównego pulpitu wysyła sygnał gotowości do menedżera sesji. Czas od startu procesu zapisuje się w `desktop-startup.log`.
- Osobny wątek STA odczytuje ikony i polecenia aplikacji Windows. Przy starcie siatka korzysta z lokalnej pamięci ikon `desktop-icons-v1.bin` (do 8 MiB). Podglądy zdjęć i modeli pozostają w pamięci RAM. Zmiana stanu Kosza podmienia tylko jego ikonę.
- `IconGrid.cs` obsługuje zaznaczanie, przeciąganie ikon i układ `desktop-icons.json` na monitorach. Shift + PPM otwiera menu systemowe. „Pokaż więcej opcji” otwiera je przy wybranej ikonie.
- `DesktopMenu.cs` udostępnia szybkie akcje pliku, polecenia aplikacji i użytkownika, widok, sortowanie, tworzenie, ustawienia Windows i stan Kosza. Potwierdzanie upuszczenia do Kosza jest opcjonalne.
- `Displays.cs` przechowuje tapety i rozróżnia upuszczenie na folder, aplikację, jej skrót i Kosz. Siatki monitorów dzielą plik pozycji. Przy odłączeniu monitora jego ikony są widoczne na głównym ekranie.
- `ExplorerLayout.cs` zapisuje pozycje widocznych ikon Explorera na życzenie instalatora i importuje je raz przy starcie z kopią poprzedniego układu. Siatka i zegar uwzględniają górną lub dolną krawędź paska.
- `Previews.cs` w tle dekoduje zdjęcia i osadzone podglądy 3MF oraz rysuje modele STL. Przy braku podglądu pozostaje ikona Windows.
