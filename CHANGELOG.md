# Changelog

## 1.2.1

- A text about lawful use and the responsibility of the user is shown once, before the app starts, on Windows and Android. It is in the README too.

## 1.2.0

- **Results appear as soon as the first indexer answers**, on Windows and Android, for books and audiobooks. Before, the list stayed empty until the slowest one had answered. What you chose and where you scrolled to stay as more results come.
- Two lines under the results say which indexers are still being waited for and which don't work now.
- An indexer that fails no longer matters while others answer, and it isn't asked again in the same search.
- When you want a book in Greek, the note that there is no Greek release comes only after all indexers have answered.
- Another choice of language asks the indexers again. Before, the results of the earlier choice stayed.
- The debug log says how long each indexer took and how many results it had.

## 1.1.1

- Windows: after another choice in Network, the catalogue and the covers stopped loading until EbookScout was started again (error 407). They follow the new choice at once now.
- Windows: when the catalogue can't be reached, it is tried again by itself also while the shelf of last time is shown.
- Windows: the update button no longer shows an error when the new version is already coming down.
- Windows: EbookScout says when a rule of the firewall keeps phones out, and the debug log shows whether a phone looked for this computer.

## 1.1.0

- **The phone finds the computer by itself.** Open EbookScout on both: the phone asks "Is this your computer?", both show the same number, and you press Allow on the computer. The QR code and the four digits are still there.
- When the router gives the computer another address, or the computer does not know the phone any more, the phone finds it again and asks.
- On the phone, shelves and languages are two lists in one row, so nothing hides beyond the edge of the screen and more covers fit.
- Windows: EbookScout asks once whether phones may find this computer. Prowlarr opens to the home network only after you allowed a phone. "Stop phone access" ends everything.

## 1.0.0

First release, for Windows and Android.

- **Android app.** The same shelves, search, languages and downloads as on Windows. It searches with the Prowlarr of your computer, and saves books in Download/EbookScout.
- **Connect phone** (left menu, and Settings): a QR code that installs the Android app, and a QR code or four digits that connect it. Phones reach the computer only after this was pressed, and "Stop phone access" ends it.
- **Audiobooks.** The page of a book has Ebook and Audiobook. An audiobook comes whole, also when it has one file for every chapter. On Android it plays in the app, also with the screen off, and goes on where you stopped. On Windows it opens in your player.
- **Covers appear at once.** They are loaded together and before you scroll to them, and they are kept, so the next start shows the last shelf immediately.
- **Export indexers** in Settings, next to Import indexers.
- A Setup for Windows besides the portable zip, and new versions by themselves on both.

## 0.2.0 (not released)

- The language of every release is shown before the download, also when its name does not say it ("Probably English"), and there is a note when no Greek one was found.
- With "Greek first" the search does not stop at the first English release, and it also looks for releases that say "greek".
- A finished book is opened and its real language is shown in My books. When it is not the Greek one that was wanted, the book can be downloaded again.

## 0.1.1 (not released)

- "Greek first" and "English first" now also order the wall: books that exist in that language come first, on every shelf and in the search, and then all the others. A book with a Greek edition whose Greek title is not known is marked "Also in Greek".

## 0.1.0 (not released)

- First step for Windows: catalogue, search on the indexers of Prowlarr, download of one book out of a torrent, My books.
