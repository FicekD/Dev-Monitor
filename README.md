# Dev Monitor

A small personal dashboard that lives in the system tray. It shows

- How much of the Claude 5-hour and weekly limits is used and when they reset
- Codex usage limits and reset times for the local Codex installation
- How many GitHub Actions minutes are left this month
- Long-term history of hardware temperatures and fan speeds.
- Which processes use the CPU, memory and video memory, live and over the last 30 days.

It is built with .NET 10 and Avalonia. Sensor readings come from LibreHardwareMonitor.
