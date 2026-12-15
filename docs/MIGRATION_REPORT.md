# Migration

- Wikaar/Capsul-2.0 main и migration/capsul-dock: 7a21998cec01f0c4c7db856ed1885cfa83259c3e, 59 файлов
- Wikaar/Capsul-Dock dev: 5056c84df5031e5574b95a2e07381b27a9247fce, 329 файлов

Оба интерфейса используют WPF .NET 10. Dock требует Windows SDK 19041. Сборка, выпуск с загрузкой внешних программ и плановая проверка upstream из Dock остаются вне активного каталога workflows.

Импорт fdabb5a. Дерево Dock в этом коммите и корень dev имеют одинаковый Git tree dda5c9305456542b06a1f5906a8f1815760de4ad, включая бинарные файлы и режимы. Последующие коммиты изменяют импорт. Вложенное содержимое .github не активно. В решении 16 проектов. Отдельная точка входа Desktop удалена, ресурсы перенесены в Dock. PR https://github.com/Wikaar/Capsul-2.0/pull/12 остаётся черновиком.
