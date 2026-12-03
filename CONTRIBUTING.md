# Участие в разработке

Спасибо за интерес к Lofi Fireplace! Ниже — всё, что нужно, чтобы собрать проект, прогнать проверки и прислать изменения.

## Требования

- **.NET SDK 8.** Сборка и проверки работают на любой ОС (Linux, macOS, Windows) — именно так их выполняет CI. Запуск самого приложения возможен только на Windows.
- Для запуска LIGHT на Windows нужен .NET Framework 4.8 (встроен в Windows 10/11); FULL самодостаточен — .NET 8 уже вшит в EXE.

## Проверки и сборка

```bash
# Проверки основной логики (Windows не нужен)
dotnet run --project tests/Tests.csproj -c Release

# LIGHT — один EXE на .NET Framework 4.8
dotnet publish light/LofiFireplace.Light.csproj -c Release -o package-light

# FULL — один самодостаточный EXE на .NET 8
dotnet publish full/LofiFireplace.Full.csproj -c Release -o package-full
```

Те же команды выполняет CI ([`.github/workflows/build.yml`](.github/workflows/build.yml)) на каждый PR и пуш в `main`.

## Форматирование

В репозитории закреплён [CSharpier](https://csharpier.com) (`.config/dotnet-tools.json`):

```bash
dotnet tool restore
dotnet csharpier --check .   # проверить форматирование
dotnet csharpier .           # отформатировать
```

Форматирование пока не проверяется в CI, поэтому прогоняйте его локально перед отправкой PR.

## Pull request

1. Создайте ветку от `main`.
2. Держите PR сфокусированным на одной задаче.
3. Перед отправкой прогоните проверки и сборку локально или дождитесь зелёного CI.
4. Опишите, что изменено и зачем; для исправлений ошибок добавьте шаги для воспроизведения.

Шаблон с чек-листом подставится автоматически.

## Сообщения об ошибках и идеи

Используйте формы в разделе Issues: «Сообщение об ошибке» и «Идея / улучшение». В сообщении об ошибке укажите версию (LIGHT или FULL) и приложите лог из «Дебаг / ошибки».

## Где что лежит

- [README.md](README.md) — возможности, установка, структура проекта.
- [MAINTAINERS.md](MAINTAINERS.md) — архитектура и карта модулей.
- [AUDIT.md](AUDIT.md) — журнал проверок и границы верификации.
