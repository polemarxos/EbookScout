<p align="center"><img src="docs/icon.png" width="160" alt="EbookScout"></p>

# EbookScout

**Ελληνικά** · [English](#english)

Βρίσκεις ένα βιβλίο, και το EbookScout το ψάχνει στους indexers του δικού σου [Prowlarr](https://prowlarr.com) και το κατεβάζει. Για **Windows**.

> Βρίσκεται σε ανάπτυξη. Δεν υπάρχει ακόμα έκδοση για λήψη.

![Βιβλία](docs/windows-books-el.png)

![Σελίδα βιβλίου](docs/windows-book-el.png)

![Τα βιβλία μου](docs/windows-my-books-el.png)

## Τι κάνει

- **Κατάλογος** ανά κατηγορία και αναζήτηση με τίτλο ή συγγραφέα, από το [Open Library](https://openlibrary.org).
- **Αναζήτηση στους indexers** μόνη της, μόλις ανοίξεις ένα βιβλίο. Καταλαβαίνει ελληνικά, λατινικά και greeklish. Αν ο κατάλογος δεν ξέρει το βιβλίο, ψάχνει ακριβώς αυτό που έγραψες.
- **Πρώτα η γλώσσα και η μορφή που προτιμάς.**
- **Η γλώσσα φαίνεται** πριν τη λήψη, και μετά ελέγχεται μέσα στο ίδιο το βιβλίο.
- **Μόνο το βιβλίο που ζήτησες,** ακόμα και από torrent με εκατοντάδες. Αν δεν είναι σίγουρο ποιο είναι, σε ρωτά.
- **Μόνο βιβλία:** EPUB, PDF, MOBI, AZW3, FB2, TXT, RTF, DJVU, CBZ, CBR. Ελέγχεται και το περιεχόμενο, όχι μόνο η κατάληξη.
- **Δικό του Prowlarr,** που κατεβαίνει και στήνεται μόνο του. Δεν ενοχλεί άλλο Prowlarr στον ίδιο υπολογιστή.
- **Δίκτυο:** όλα μόνο από μία διεπαφή δικτύου ή μόνο μέσω WireGuard. Αν είναι εκτός, δεν στέλνεται τίποτα.

Το EbookScout δεν περιέχει βιβλία ούτε indexers. Κατέβαζε μόνο ό,τι έχεις δικαίωμα.

## English

You find a book, and EbookScout looks for it on the indexers of your own [Prowlarr](https://prowlarr.com) and downloads it. For **Windows**.

> In development. There is no release to download yet.

![Page of a book](docs/windows-book-en.png)

- **Catalogue** by shelf, and search by title or writer, from [Open Library](https://openlibrary.org).
- **Searches your indexers by itself** when you open a book, in Greek, Latin letters and Greek written with Latin letters. If the catalogue does not know the book, it looks for exactly what you typed.
- **The language and format you like come first.**
- **The language is shown** before the download, and checked inside the book itself afterwards.
- **Only the book you asked for,** even from a torrent with hundreds. When it is not sure which one it is, it asks.
- **Only books:** EPUB, PDF, MOBI, AZW3, FB2, TXT, RTF, DJVU, CBZ, CBR. The content is checked too, not only the file name.
- **Its own Prowlarr,** downloaded and set up by itself. It leaves any other Prowlarr on the computer alone.
- **Network:** everything only through one network interface, or only through WireGuard. When that is down, nothing is sent.

EbookScout contains no books and no indexers. Download only what you have the right to.

## Build

Go and the .NET 10 SDK are needed.

```
net/build.sh windows
dotnet test windows/tests/EbookScout.Tests
dotnet publish windows/EbookScout -c Release -r win-x64 --self-contained true -o out/EbookScout
```
