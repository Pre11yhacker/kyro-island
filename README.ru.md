# Kyro Island

Kyro Island — настраиваемый островок для Windows: управление музыкой, погода, время, виджеты, темы и плагины. Эта папка содержит исходный код и подготовлена как отдельный репозиторий GitHub.

## Сборка в Windows

1. Установите **.NET 10 SDK** и **WebView2 Runtime**.
2. Откройте эту папку в терминале и запустите `build-release.bat` либо выполните:

   ```powershell
   dotnet publish .\src\KyroIsland\DynamicIsland.csproj -c Release -r win-x64 --self-contained true -p:PublishTrimmed=false -o .\dist
   ```

3. Готовое приложение появится в `dist`. Храните все файлы из этой папки вместе.

При первой сборке NuGet восстановит пакеты из источников, указанных в проекте. Во время работы приложение не загружает файлы из GitHub прежнего автора Dynamic Island.

## Плагины

SDK плагинов находится в `src/KyroIsland.PluginSdk`. Описание API и примеры — в [PluginDevelopment.md](PluginDevelopment.md).

## Исходный код

Этот репозиторий содержит полный исходный код Kyro Island. Клонируйте его через Git или GitHub Desktop. Инструкция по сборке находится выше, описание API плагинов — в [PluginDevelopment.md](PluginDevelopment.md).

## Лицензия

Условия лицензии и сведения об авторстве находятся в [LICENSE](LICENSE) и [NOTICE.md](NOTICE.md).


