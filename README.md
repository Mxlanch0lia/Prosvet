# Просвет

Простое окно для Windows вместо консоли: обход блокировок Discord и YouTube и прокси для Telegram в одной программе.

Внутри работают неизменённые [zapret-discord-youtube](https://github.com/Flowseal/zapret-discord-youtube) (Flowseal, на основе [zapret2](https://github.com/bol-van/zapret2) от bol-van) и [tg-ws-proxy](https://github.com/Flowseal/tg-ws-proxy) (Flowseal). «Просвет» — отдельная программа, а не официальная версия этих проектов.

## Как пользоваться

1. Распакуйте архив целиком и запустите `Prosvet.exe`. Нужны Windows 10 или 11 (64 бита) и права администратора.
2. Нажмите «Подобрать»: программа сама найдёт способ обхода, который работает у вашего провайдера.
3. Для Telegram включите переключатель и один раз нажмите «Подключить Telegram».

Ничего дополнительно ставить не нужно. Антивирус может ругаться на WinDivert, драйвер перехвата трафика, без которого обход не работает.

## Сборка

Нужны .NET SDK 10 и Windows. Первая команда скачивает сторонние части и проверяет их контрольные суммы.

```powershell
powershell -ExecutionPolicy Bypass -File build\get-payload.ps1
powershell -ExecutionPolicy Bypass -File build\publish.ps1
```

Готовая папка и архив появятся в `artifacts`.

## Лицензия

[MIT](LICENSE). Лицензии сторонних частей перечислены в [THIRD-PARTY.md](THIRD-PARTY.md).
