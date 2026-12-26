# NEXUS: FRONTLINES

**NEXUS: FRONTLINES** — 2D-стратегия и симулятор государств для Windows.

## Нативное приложение Windows

Версия 0.3.0 переносит интерфейс игры на **C# и WPF** — стандартную технологию настольных Windows-приложений. Игровой интерфейс больше не использует HTML, CSS, JavaScript, Electron или встроенный браузер.

В [GitHub Releases](https://github.com/aekukeldo-wq/NEXUS-FRONTLINES/releases) публикуются:
- `NEXUS FRONTLINES.exe` — автономное приложение Windows x64.
- `NEXUS-FRONTLINES-...-setup-x64.exe` — установщик с ярлыками в меню «Пуск» и на рабочем столе.

Для запуска не нужны браузер, Node.js или установленный .NET Runtime.

## Технологии
- C# / .NET 8
- WPF — нативный настольный интерфейс Windows
- Self-contained single-file publish для Windows x64

## Сборка
Требуется .NET 8 SDK на Windows:
```powershell
dotnet restore NEXUS.Frontlines.csproj
dotnet publish NEXUS.Frontlines.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o publish
```

## Функции прототипа
- Выбор одного из восьми государств.
- Стилизованная карта с выбором стран мышью.
- Казна, население, образование, уровень жизни и специалисты.
- Строительство школ, дорог, академий вайбкодинга и заводов.
- Улучшение ИИ, производство техники и автономное развитие других стран.

## Дальнейшее развитие
Сохранения, экономика и торговля, дипломатия, военная система, изменение границ, большая карта и оптимизация симуляции.
