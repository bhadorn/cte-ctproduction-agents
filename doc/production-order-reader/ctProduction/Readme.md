---
id: ctproduction-agents-production-order-reader-import
title: "ProductionOrder-Reader: ctProduction configuration"
subject: "Configuration to import into ctProduction 2.3 for the Excel sync of production orders"
keywords: [ctProduction, ProductionOrder, ProductionJob, sync action, pipeline template, ProductionOrder.Agents, HOS.ProductionOrderImport, import]
---

# ctProduction configuration for the ProductionOrder-Reader

The numbered files in this folder are **import files** in the entity export format of the platform. Import them in the order of their numbers into a platform with **ctProduction 2.3**. Use a **test tenant** first. The target that feeds the sync is `HOS.ProductionOrderImport` of `src/ProductionOrder.Agents`, described in [ProductionOrder-Reader.md](../ProductionOrder-Reader.md).

| File                                          | What it imports                                                                                                              |
| :-------------------------------------------- | :--------------------------------------------------------------------------------------------------------------------------- |
| `01.Pipeline.ProductionOrderSync.Sync.json`   | Pipeline template `Pipeline.ProductionOrderSync.Sync`: one job that runs the script `Platform.ProductionOrderSync.cs` on the skill `ProductionOrderSync` of the gateway. It hands over the orders and jobs that have an `ExternalReference` |
| `02.ProductionOrder.ActionConfiguration.json` | The `ActionConfiguration` of `ProductionOrder` of ctProduction 2.3 plus `sync`, which runs the pipeline template of file 01  |
| `03.ProductionJob.ActionConfiguration.json`   | The `ActionConfiguration` of `ProductionJob` of ctProduction 2.3 with `AgentAccessible` on `stop`, so that the sync can stop a running job whose row is gone |
| `04.Task.ProductionOrder.ExcelSync.json`      | Task `Task.ProductionOrder.ExcelSync`: runs the action `sync` of `ProductionOrder`. Start it with the button `Run` in the task list |

ctProduction 2.3 brings the action `sync` on `ProductionOrder` itself; do not create a second one. It is hidden in the list of production orders (`VisibleRankOnListView` 0). Use the task, or set the rank of the action to 1 or more to get a button in the list.

## Import

Import every file with the import function of the platform (role System Admin): `PipelineTemplate` for 01, `Model` (address `/Model/ListView`) for 02 and 03, `Task` for 04. The same files can be sent to `directimport` of the REST interface, as shown in the [Readme of the maintenance configuration](../../excel-reader/ctProduction/Readme.md#import). Each call answers with `"state": "Succeeded"`; importing a file again changes nothing.

Files 02 and 03 contain the whole `ActionConfiguration` of the ctProduction version they were taken from. If you changed the action configuration of your models, add these entries to your own configuration instead of importing the files:

```json
"sync": { "ExecutionPolicy": "POLICY_Supervisor", "PipelineTemplateId": "11a5891b-b3f2-402c-afdf-df2f7e87c7d6" }
```

and in the entry `stop` of `ProductionJob`: `"AgentAccessible": true`.

Check after the import that the pipeline template refers to the skill `ProductionOrderSync` of the gateway (`SkillId` in file 01 equals the id of the skill in `src/ProductionOrder.Agents/HOS.ProductionOrderImport/Devices/DemoProductionOrderReader.json`) and that `OperationScriptName` is `Platform.ProductionOrderSync.cs`.

## Check the import

After the four imports the platform holds: the entry `sync` in the `ActionConfiguration` of `ProductionOrder`, `AgentAccessible` on `stop` of `ProductionJob`, the pipeline template `Pipeline.ProductionOrderSync.Sync` and the active task `Task.ProductionOrder.ExcelSync`. Run the task once and check the pipeline in the list `Pipeline` for errors.

## Fixed ids

`ProductionOrder` `0d693d2b-707c-41a2-9d24-1493c53635ca` and `ProductionJob` `3d68fc06-56b6-4c59-9658-0377dfdfdf9c` are model ids of ctProduction and are used by the script unchanged. The ids of this example: skill `ProductionOrderSync` `6a3ec250-f52d-4074-8929-aa0cd85ae389`, pipeline template `11a5891b-b3f2-402c-afdf-df2f7e87c7d6`, task `d4151d00-4e55-4ae0-96d7-e76e5cba7237`. The script finds the device by its type `ProductionOrderReader`, not by its id.
