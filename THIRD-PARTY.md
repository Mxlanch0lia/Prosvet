# Сторонние компоненты

Сведения ниже взяты из файлов в `payload/` и из метаданных Python-пакетов. Если версия или лицензия в файлах не указана, это отмечено прямо в таблице.

| Компонент | Версия | Автор | Лицензия | Ссылка |
| --- | --- | --- | --- | --- |
| zapret-discord-youtube | 2.0.0 | Flowseal; в `LICENSE.txt` также указан bol-van | MIT (`payload/zapret/LICENSE.txt`) | https://github.com/Flowseal/zapret-discord-youtube |
| zapret2 | не указана в файлах | bol-van | MIT (`payload/zapret/LICENSE.txt`) | https://github.com/bol-van/zapret2 |
| WinDivert | 2.2 (из версии `WinDivert64.sys`) | basil00 (Basil) | LGPL-3.0 или GPL-2.0 на выбор (указано в `payload/zapret/LICENSE.txt`) | https://github.com/basil00/WinDivert |
| Cygwin runtime (`cygwin1.dll`) | 3.4.10 (из версии файла) | Cygwin Authors / Red Hat (из копирайта файла) | LGPL-3.0-or-later (https://cygwin.com/licensing.html) | https://cygwin.com |
| tg-ws-proxy | 1.12.0 | Flowseal | MIT (`payload/telegram/app/LICENSE`) | https://github.com/Flowseal/tg-ws-proxy |
| CPython | 3.13.9 | Python Software Foundation | PSF License Version 2 (`payload/telegram/LICENSE.txt`) | https://www.python.org |
| anyio | 4.16.0 | Alex Grönholm | MIT | https://anyio.readthedocs.io |
| certifi | 2026.11.20 | Kenneth Reitz | MPL-2.0 | https://github.com/certifi/python-certifi |
| cffi | 2.1.1 | Armin Rigo, Maciej Fijalkowski | MIT-0 | https://cffi.readthedocs.io |
| cryptography | 51.0.1 | Python Cryptographic Authority and individual contributors | Apache-2.0 OR BSD-3-Clause | https://github.com/pyca/cryptography |
| h11 | 0.16.0 | Nathaniel J. Smith | MIT | https://github.com/python-hyper/h11 |
| h2 | 4.4.1 | Cory Benfield | MIT | https://github.com/python-hyper/h2 |
| hpack | 4.2.0 | Cory Benfield | MIT | https://github.com/python-hyper/hpack |
| httpcore | 1.0.9 | Tom Christie | BSD-3-Clause | https://www.encode.io/httpcore |
| httpx | 0.28.1 | Tom Christie | BSD-3-Clause | https://www.python-httpx.org |
| hyperframe | 6.2.1 | Cory Benfield | MIT | https://github.com/python-hyper/hyperframe |
| idna | 3.22 | Kim Davies | BSD-3-Clause | https://github.com/kjd/idna |
| pycparser | 3.12 | Eli Bendersky | BSD-3-Clause | https://github.com/eliben/pycparser |
| sniffio | 1.3.1 | Nathaniel J. Smith | MIT OR Apache-2.0 | https://github.com/python-trio/sniffio |
| typing_extensions | 4.16.0 | Guido van Rossum, Jukka Lehtosalo, Łukasz Langa, Michael Lee | PSF-2.0 | https://github.com/python/typing_extensions |

Тексты лицензий Python-пакетов сохранены в `payload/telegram/lib/*.dist-info` (папки `licenses/` или файлы `LICENSE*`).

В готовую сборку также входит среда .NET (автор Microsoft, лицензия MIT), её лицензия и уведомления лежат в `licenses/dotnet`.

## WinDivert и Cygwin (LGPL)

`WinDivert.dll`, `WinDivert64.sys` и `cygwin1.dll` входят в «Запрет» и поставляются без изменений, отдельными файлами в `payload/zapret/bin`. Их можно заменить своей сборкой. «Просвет» использует WinDivert на условиях LGPL-3.0.

Тексты лицензий: `licenses/LGPL-3.0.txt` и `licenses/GPL-3.0.txt` (LGPL дополняет GPL).

Исходный код:

- WinDivert: https://github.com/basil00/WinDivert (версия 2.2)
- Cygwin: репозиторий `newlib-cygwin`, папка `winsup`, как его получить: https://cygwin.com/git.html (версия 3.4.10)
