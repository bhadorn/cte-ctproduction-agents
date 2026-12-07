---
id: ctproduction-agents-production-order-reader
title: "ProductionOrder-Reader: sync of production orders from an Excel file"
subject: "Target HOS.ProductionOrderImport of the ProductionOrder.Agents project: reads an Excel file with the FileReader and syncs its rows into ctProduction production orders and jobs"
keywords: [ctProduction, ProductionOrder.Agents, HOS.ProductionOrderImport, Excel-Reader, FileReader, xlsx, ProductionOrder, ProductionJob, FA number, sync, pipeline, skill]
---

# ProductionOrder-Reader

The target **`HOS.ProductionOrderImport`** of the project `src/ProductionOrder.Agents/ProductionOrder.Agents.h2proj` reads an Excel file with the HumanOS **FileReader** (`xlsx:` addresses) and a script turns the rows into **production orders with one production job each** in ctProduction. A row is one production order (FA, "Fertigungsauftrag"); its FA number is the key. The sync creates orders and jobs for new rows, updates those that are still in the file and finishes the jobs whose row disappeared.

It works like the [Excel-Reader of the maintenance orders](../excel-reader/Excel-Reader.md); this page describes what is different.

> **The sync does not run when the file is saved.** Start it with **Run** on the task `Task.ProductionOrder.ExcelSync` in the task list, or call the REST action `sync` on `ProductionOrder`.

The configuration that the platform needs (pipeline template, action configuration, task) is delivered as import files in [`ctProduction/`](./ctProduction/Readme.md).

## Architecture

```text
ProductionOrders.xlsx  (src/ProductionOrder.Agents, e.g. an export of the ERP)
        │  FileReader, address xlsx:$.Tabelle1  (read only)
        ▼
gateway of the target HOS.ProductionOrderImport ── device DemoProductionOrderReader ── data node SheetData (whole sheet as JSON array)
        │
Task.ProductionOrder.ExcelSync (Run)  ──►  ctProduction action "sync" on ProductionOrder
                                                  │
                                                  ▼
                                   pipeline Pipeline.ProductionOrderSync.Sync
        │
        ▼
script Platform.ProductionOrderSync.cs  (skill ProductionOrderSync, agent Actor of the device)
        │  compares the sheet with the existing ProductionOrder and ProductionJob records
        ▼
ctProduction: create / update orders and jobs, finish or stop jobs whose row is gone
```

## Prerequisites

- A licensed HumanOS IoT Runtime with Excel support in the FileReader: version **2.12.0.6863 or newer** (the target uses `HumanOS.IoT.Runtime win-x64` 2.12). A trial runtime reads the Excel file but cannot join the platform
- HumanOS IoT Designer to build the target `HOS.ProductionOrderImport`
- ctProduction **2.3** (it brings the action `sync` on `ProductionOrder`), a **test** tenant and the configuration of the folder [`ctProduction/`](./ctProduction/Readme.md) applied to it. **Use a test tenant. The sync finishes every job that has an external reference and whose row is not in the Excel file, regardless of who created it.**
- To start and stop jobs on a machine: the gateway of the target `HOS.Simulators` (project `src/Workplace.Agents/Workplace.Agents.h2proj`) running, so that the platform knows the workplace `Milling Center X`
- Microsoft Excel to change the demo file

## Quick Start

1. Start a ctProduction 2.3 test platform and note the code of your tenant.
2. Import the four files of [`ctProduction/`](./ctProduction/Readme.md) in the order of their numbers.
3. Open `ProductionOrder.Agents.h2proj` in the Designer. Set the property `PlatformTenant` of the device `DemoProductionOrderReader` to the code of your tenant (the demo uses `global`). Check that the target `HOS.ProductionOrderImport` carries the shared node space settings and the `ServiceId` of your platform (see [Build and Run](#build-and-run)), then build it.
4. Start the gateway and wait for `Successfully connected to the master controller` and `Actor 'Actor' registered` in its log.
5. In the platform open the list `Task`, select `Task.ProductionOrder.ExcelSync` and press `Run`.
6. Check the result: 5 production orders with one job each, see [Check the result](#check-the-result).
7. Change `ProductionOrders.xlsx`, save it, press `Run` again: the steps of the [Demo](#demo).

## Key Concepts

- **Manual trigger, one fixed file, read only, the whole sheet as one value, relative path:** as for the [maintenance orders](../excel-reader/Excel-Reader.md#key-concepts). The file is `ProductionOrders.xlsx` next to `ProductionOrder.Agents.h2proj`; the device address is `..\..\..\ProductionOrders.xlsx`. For a gateway installed somewhere else (for example an ERP export folder) set the device address to the absolute path of the file.
- **Identity of an order.** The column `FA-Nummer` is the key. It is stored as `ExternalReference` of the order and of its job, and as `OrderNumber` of the order. Keep the column formatted as text. The ids of new orders and jobs are derived from the FA number, so a sync that runs twice never creates a second order. A job that exists stays in the order it belongs to. A deleted order or job is not created again: the sync updates the deleted record, which stays deleted.
- **One job per order.** Every order gets exactly one job (`Sequence` 1). The job is written inside the list `Jobs` of its order: ctProduction 2.3 sets the parent of a job only this way.
- **Only rows with a material.** A row without `Material (aus der Projektposition)` is ignored (in an ERP export such a row is the project header, not a production step). Of rows with the same FA number the first one with a material wins; the others are named in the pipeline log.
- **No workplace.** A new job is `Ready` and has no workplace. The operator starts it on a machine in the portal (action `Start`, choose the workplace). The sync never changes state or workplace of a job that exists. It changes `TotalQuantity` of order and job only while the job is not on a machine (state below 300): the machine keeps the quantity it got at the start.
- **Job of a vanished row.** A job whose row is gone is finished: state `Done` (900) when it is not on a machine (below 300). A job that is on a machine (setup or production, 300 to 899) is stopped with the action `stop` of `ProductionJob`, so the machine agent clears its current job. The stop is called through the agent command of the platform: it needs the device property `PlatformTenant` and the entry `AgentAccessible` of file 03. A stop that fails is logged and tried again on the next sync. Jobs without external reference (created by hand) are never touched.
- **Done is final.** A job in state `Done` (900 and above) stays done; a row for it is ignored and its order is not reopened.
- **Empty sheet.** A sheet without the column `FA-Nummer` or without a row that has both `FA-Nummer` and a material stops the sync with an error instead of finishing every job.

## Excel columns

The columns are: `Express`, `Priorität (FA)`, `Projektnummer`, `FA-Nummer`, `Material (aus der Projektposition)`, `Arbeitsschritt`, `Reserviert`, `Reserviert am`, `Tätigkeit`, `Startdatum`, `Fertigzustellen bis`, `PerStd.`, `MaStd.`, `Stückzahl`, `Abarbeitungsgrad`, `Vorgänger fertig seit`, `Lieferdatum (aus Projekt)`. The sync uses `FA-Nummer`, `Material (aus der Projektposition)`, `Arbeitsschritt`, `Stückzahl`, `Startdatum`, `Express` and `Priorität (FA)`; keep these headers.

| Field                                | From                                                                                    |
| :----------------------------------- | :-------------------------------------------------------------------------------------- |
| Order `Name`, job `Name`             | `Arbeitsschritt`                                                                         |
| Order `ExternalReference`, `OrderNumber`; job `ExternalReference` | `FA-Nummer`                                                 |
| Order and job `TotalQuantity`        | `Stückzahl`; not written when empty, not a number (a text with a comma counts as not a number) or when the job is on a machine |
| Order `Priority`                     | `Highest` when `Express` is true (or 1), else `High` when `Priorität (FA)` is 1, else `Medium` |
| Job `SetStartDate`                   | `Startdatum`; an Excel number is converted, a text that is not a date is logged and not written |
| Job `State`, `Sequence`              | `Ready` (200) and 1, only when the job is created                                        |

## Project contents

| Path (below `src/ProductionOrder.Agents`)                             | Purpose                                                          |
| :-------------------------------------------------------------------- | :--------------------------------------------------------------- |
| `ProductionOrder.Agents.h2proj`                                       | Designer project; the target `HOS.ProductionOrderImport` and the device template `Excel-Reader` are entries of it |
| `ProductionOrders.xlsx`                                               | Demo data: 6 rows, 5 FA numbers, sheet `Tabelle1`                |
| `HOS.ProductionOrderImport/Devices/DemoProductionOrderReader.json`    | Device of the target, created from the template; its property `Type` = `ProductionOrderReader` is how the sync script finds it, `PlatformTenant` is the tenant code for the stop of a job |
| `default/Scripts/Workflows/Platform.ProductionOrderSync.cs`           | The sync script run by the ctProduction pipeline                 |
| `DeviceTemplates/Excel-Reader.json`                                   | Device template with the data node `SheetData`, the agent `Actor` and the skill `ProductionOrderSync` |
| `globalids.json`                                                      | Ids of the nodes of the device                                   |

## Build and Run

As for the [maintenance orders](../excel-reader/Excel-Reader.md#build-and-run), with the target `HOS.ProductionOrderImport`: set the shared node space and the `ServiceId` of your platform in the target, build it in the Designer and start it:

```text
HumanOS.IoT.Gateway.exe -AppSettingsDir="<project folder>\Build\HOS.ProductionOrderImport"
```

The log shows `File watcher started on file ...ProductionOrders.xlsx` and, with the platform connection, `Successfully connected to the master controller` and `Actor 'Actor' registered`.

## Demo

All steps change `ProductionOrders.xlsx` (save the file, you can keep it open in Excel) and then start the sync again with `Run` on the task `Task.ProductionOrder.ExcelSync`, or with the REST interface:

```text
POST https://<ctProduction host>/api/v2/<tenant code>/entities/executeaction
Authorization: Bearer <token>
Content-Type: application/json

{ "ActionName": "sync", "CollectionId": "0d693d2b-707c-41a2-9d24-1493c53635ca" }
```

| Step | What you change in the Excel file                                                   | What the sync does                                                        |
| :--- | :---------------------------------------------------------------------------------- | :------------------------------------------------------------------------ |
| 1    | Nothing, run the sync                                                               | Creates 5 orders with one `Ready` job each. FA `92000001` has two rows: the first has no material and is ignored, the second is used |
| 2    | Change `Stückzahl` of FA `92000004` (its job is `Ready`)                            | Updates `TotalQuantity` of the order and its job. A job on a machine keeps its quantity |
| 3    | Change `Startdatum` of FA `92000004`                                                | Updates `SetStartDate` of the job                                         |
| 4    | Set `Express` of FA `92000005` to `TRUE`                                            | The order gets the priority `Highest`                                     |
| 5    | Add a row: FA `92000099`, a material, an `Arbeitsschritt`, a `Stückzahl`            | Creates a new order with its job                                          |
| 6    | Add a row with an existing FA number and a material                                 | The row is ignored, the pipeline log names the duplicate                  |
| 7    | Delete the row of a job that is `Ready`                                             | The job goes to `Done`                                                    |
| 8    | Start a job on `Milling Center X` in the portal, delete its row, run the sync        | The job is stopped on the machine (`stop`) and is `Done`                  |
| 9    | Add the deleted row again                                                           | The job stays `Done` and the row is ignored                               |

## Check the result

**Logs.** After a sync the gateway log shows `Trigger: sync`, `Production order sync: N change(s), M running job(s) to stop, from R Excel row(s).` and `Job successfully finished.` Ignored rows (duplicates, numbers or dates that cannot be read) are named in the pipeline log.

**Orders and jobs.** After step 1:

| Check            | Expected                                                                       |
| :--------------- | :----------------------------------------------------------------------------- |
| Count            | 5 production orders (FA `92000001` to `92000005`), each with one job           |
| `Name`           | `Arbeitsschritt` of the row, e.g. `Demo clamping plate 01 - hard milling`     |
| `Priority`       | `Highest` for `92000001` (Express), `High` for `92000002` and `92000003`, `Medium` for the others |
| Job              | state `Ready`, `Sequence` 1, no workplace, `SetStartDate` = `Startdatum`       |

## Troubleshooting

The [troubleshooting of the maintenance orders](../excel-reader/Excel-Reader.md#troubleshooting) applies with these names: skill `ProductionOrderSync` (`6a3ec250-f52d-4074-8929-aa0cd85ae389`), device type `ProductionOrderReader`, task `Task.ProductionOrder.ExcelSync`. In addition:

| Symptom                                                         | Cause and remedy                                                                                              |
| :-------------------------------------------------------------- | :------------------------------------------------------------------------------------------------------------ |
| `Error converting value "<guid>" to type 'TEntityDataJM'`       | An older script that writes the job ids into `Jobs` of the order. ctProduction 2.3 needs the job inside the list; build the target with the current script and restart the gateway |
| `Field 'Sequence' with value '0' is not unique`                 | A job was written without its order. Same cause and remedy as above                                           |
| Sync stops with `The Excel sheet has no usable row`             | No row has both `FA-Nummer` and a material, or the column `FA-Nummer` is missing. Intended: a broken export does not finish every job |
| `Stop of job ... failed`, the job stays on the machine          | The agent may not call `stop`: import file 03. Or `PlatformTenant` of the device is not the code of your tenant. Or the machine agent of the workplace is not running. The next sync tries again |
| `No device with the property 'PlatformTenant' found; the tenant 'global' is used` | Add the property `PlatformTenant` to the device                                                  |

## Limits

- One fixed file name, existing at gateway start.
- One job per order; orders with several operations are not modelled.
- The sync runs when the `sync` action is called (REST, the task `Run` button or a ctProduction script); give the task a shorter trigger for a regular sync.
- The jobs get no workplace; assign it when the job is started.
