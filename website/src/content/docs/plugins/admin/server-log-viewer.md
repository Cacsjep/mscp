---
title: "Server Log Viewer"
description: "Server Log Viewer plugin for Milestone XProtect 2026 R1 and newer: browse the System, Audit and Rule-triggered logs stored in VictoriaLogs with time ranges, click-to-toggle filters and text search, no LogsQL needed."
head:
  - tag: title
    content: "Server Log Viewer Plugin for Milestone XProtect"
---
<div class="show-title">

Since XProtect 2026 R1 the server logs are stored in VictoriaLogs, and the Management Client only offers a button that opens the VictoriaLogs web UI. Finding anything there means writing LogsQL queries.

Server Log Viewer brings back the familiar Server Logs experience inside the Management Client: one node per log type in the **Server Logs** section, a time range, filter lists you tick with the mouse, a text search, a details window and CSV export. The plugin writes the queries for you.

## Requirements

- XProtect **2026 R1 or newer** (the VictoriaLogs based log system)
- The **XProtect API Gateway** on the management server (installed by default)
- A role with permission to view the log type you open

The viewer reads the logs through the API Gateway route `/API/logs/v1/{system|audit|rule}/` with your existing Management Client login. The VictoriaLogs services themselves only listen on `127.0.0.1` on the management server, so this route is what makes the viewer work from any machine.

## Quick Start

1. Open the **Management Client**
2. In the **Server Logs** section of the navigation tree, click **System Logs**, **Audit Logs** or **Rule-triggered Logs**. The logs load right away
3. Choose a **Time range**, or **Custom range** and set From/To. A custom range is applied one second after your last change
4. Use the filter dropdowns below the toolbar to narrow the results
5. Type in **Search** and press Enter (or click **Refresh**) to search the message text
6. Double-click an entry to see all of its fields

A progress bar next to the entry count shows while logs are being fetched.

## Filters

Below the toolbar is a row of filter dropdowns, one per field that occurs in the selected time range, for example **Level**, **Event type**, **Audit type**, **Permission**, **User**, **User location**, **Source type**, **Resource type** and **Resource name**. Each button shows its state (`User: all`, `User: acs\admin`, `User: 3 selected`) and is bold while it filters something.

Click a button to open its list:

- **Search** box at the top narrows the list as you type
- **Clear** removes the selection for that field
- Values come with the number of matching entries, most frequent first, and selected values stay pinned on top

A list holds the 200 most frequent values. When a field has more (say 2000 devices), the list says "Top 200 values. Type to search all.", and typing also asks the server for matching values after a short pause, so every value can be found.

- Values ticked in the same dropdown are OR-combined (Level is Error **or** Warning)
- Different dropdowns are AND-combined (Level is Error **and** Resource type is Camera)
- Ticking a value updates the results after a short pause, so several quick clicks cost one query
- **Clear filters** removes all selections and the search text

**Search** is a case-insensitive substring search in the message, resource name, user name, event type, rule name and log entry ID.

## Results

Entries are shown newest first, 500 at a time. **Load 500 more** fetches the next page for the same time range and filters. Errors and denied audit entries are highlighted red, warnings yellow. Click a column header to sort, click it again to reverse the order.

Search and filters always run on the server over the whole time range, so nothing is missed because of paging. Only the grid is paged, and the entry count is always the exact total.

- **Time** sorting is done by the server, so newest first and oldest first are always exact, even when not everything is loaded.
- **Other columns** sort the loaded entries. While not all matching entries are loaded, a yellow bar above the grid says so.
- When more than 10,000 entries match, the yellow bar suggests narrowing the time range or filters, or using **Export** to get all of them.

Double-click an entry (or press Enter) to open **Log details** with every field the entry has, including fields without a grid column. **Copy all** puts them on the clipboard.

## Export

**Export...** writes every entry that matches the current time range, search and filters (not just the loaded pages) with the visible columns. Pick the format in the save dialog:

- **CSV file**: values are always quoted, so commas and line breaks in messages stay in their cell. Opens in Excel.
- **HTML report**: a single self-contained file with a summary (log type, time range, search, active filters, export time, and which user exported it from which management server and computer) and the entries as a table. Errors and warnings are highlighted, and clicking a column header sorts it. It needs no internet connection, so it can be mailed or archived as is.

Times are local time with the UTC offset, for example `2026-12-09 08:42:01.164 +01:00`, so they stay clear in other time zones and around the daylight saving change. Excel treats such values as text, not as dates.

Entries are in the same time order as the grid (newest or oldest first). Above 500,000 entries they are written unsorted, because the server would have to sort them in memory.

The suggested file name contains the log type, management server, user and export time, for example `audit-logs-mgmt-server-ACS-admin-20261210-091500`.

**Save as PDF:** open the HTML report in Edge or Chrome and choose **Print**, then **Save as PDF**. The report is laid out for A4 landscape, with the column headers on every page. If the red and yellow highlighting is missing, turn on **Background graphics** in the print dialog.

Large exports ask for confirmation and can be cancelled. A cancelled HTML report says that it is incomplete.

## Log settings

Clicking the **Server Log Viewer** node under **MIP Plug-ins** shows the current server log settings read from the management server: retention days per log type, the system log level, the log language, and the audit options (user access logging, playback sequence length, records seen before logging). It is read-only. Reading the settings is not a log read, so it does not add audit entries.

## Notes

- **Every read is audited.** The API Gateway records each log query in the audit log as "User accessed logs". The viewer only queries when you refresh, search, change a filter, load more or export, and never polls.
- **Times** are shown in the Management Client's local time zone.
- **Server language:** XProtect stores the log field names in the server's language. The viewer maps them to English using the Management Client's own Milestone translations, so it works the same on a German, French, Japanese or any other supported installation. Column headers and the rest of the viewer stay in English.
- **Older versions:** on XProtect 2025 R2 and earlier the logs are still in the old Log Server and the built-in Server Logs node is the right tool; this plugin shows a "route not found" message there.

</div>
