# Capsule 2.0 — Design System

## Visual direction
A cinematic neural interface: deep navy surfaces, cool cyan energy, precise typography, subtle depth and purposeful motion. The Neural Core is the primary visual anchor.

## Starter tokens
| Token | Value | Use |
|---|---|---|
| Background | #080F20 | Main canvas |
| Surface | #14213D | Panels |
| Accent | #00E5FF | Active state and focus |
| Text | #F1F5FF | Primary text |
| Muted | #ABBDD9 | Secondary text |
| Border | #47557A | Separators |

These values are a starting point, not a locked final palette.

## Core states
- Standby — calm idle animation.
- Listening — audio-reactive response.
- Thinking — focused processing motion.
- Speaking — output-reactive motion synchronized to playback.
- Approval — amber while a tool request awaits confirmation.
- Error — visible, non-alarming diagnostic state.

## Motion and layout
Use smooth transitions tied to meaningful state or audio data. Respect reduced-motion settings. Animation must never block input. The desktop layout is resizable; the Neural Core remains central and supporting panels stay modular.

## Интерфейс рабочей ветки
При ширине от 900 DIP окно разделено на ядро с графиками и диалог. При меньшей ширине остаются чат и инструменты. Кнопка компактного режима открывает панель голосовых действий. Кнопка Dock рисует облегчённое ядро. Цвет состояния обновляется в обоих представлениях. При отключении анимации окон в Windows непрерывная перерисовка ядра прекращается.

На Windows 11 от сборки 22621 окно запрашивает системный материал Acrylic. При отсутствии поддержки используется тёмный градиент. Существующие темы и прозрачность Dock сохраняются. Графики хранят до 30 измерений на показатель и сбрасываются при отсутствии данных.

В разделе «Док и панель» ползунок меняет прозрачность заливки Dock и рабочего окна в диапазоне 0–42% (по умолчанию 22%). При высокой контрастности используется системная заливка. Под значками запущенных приложений видна световая полоска.

Переход между размерами занимает 220 мс. Переключение в обратную сторону начинается с текущего размера. При отключённых анимациях Windows размер меняется сразу. Для позиционирования используется рабочая область текущего монитора.
