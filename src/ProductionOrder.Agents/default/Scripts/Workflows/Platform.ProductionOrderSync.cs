/*****************************************************************************
 * Copyright (C) by CyberTech Engineering 2026 – www.cybertech.swiss         *
 *****************************************************************************
 * Project: HumanOS (R)
 * Date   : 2026
 *****************************************************************************
 * License:                                                                  *
 *   This library is protected software; you are not allowed to redistribute *
 *   whole or part of it to other companies or external persons without the  *
 *   authorization of the CEO CyberTech Engineering GmbH.                    *
 *****************************************************************************/

using HumanOS.Kernel;
using HumanOS.Kernel.Utils;
using HumanOS.Kernel.Workflow.Activity;
using HumanOS.Kernel.Processing;
using HumanOS.PeMiL.PlatformBinding.JsonModels;
using HumanOS.PeMiL.PlatformBinding.Pipelines;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using HumanOS.Kernel.DataModel;
using HumanOS.Kernel.DataModel.Space;

namespace HumanOS.IoT.Designer.Library.Scripts
{
  /// <summary>
  /// Reconciles the production order Excel sheet (ProductionOrders.xlsx) against the platform's ProductionOrder and
  /// ProductionJob records, keyed by the FA number (ExternalReference). Triggered on the ProductionOrder "sync" action.
  /// </summary>
  public class TProductionOrderSyncOperation : TAbstractPipelineOperationScriptObject
  {
    #region Constants

    private const string SheetDataNodeName = "SheetData";

    // Property Type of the Excel reader device that holds the production order sheet
    private const string ProductionOrderReaderDeviceType = "ProductionOrderReader";

    // Device property with the tenant code of the platform (input Tenant of the agent command that stops a job)
    private const string TenantProperty = "PlatformTenant";

    // Tenant used when the device has no property PlatformTenant (the tenant of a ctProduction development platform)
    private const string DefaultTenant = "global";

    // Agent command that executes a platform action (REST entities/executeaction)
    private const string ExecuteActionCommandId = "40972816-5c02-48c4-baf5-89c5cdd3fffd";

    // Excel columns
    private const string ColumnFa = "FA-Nummer";
    private const string ColumnMaterial = "Material (aus der Projektposition)";
    private const string ColumnStep = "Arbeitsschritt";
    private const string ColumnQuantity = "Stückzahl";
    private const string ColumnStartDate = "Startdatum";
    private const string ColumnExpress = "Express";
    private const string ColumnPriority = "Priorität (FA)";

    // Job states of ctProduction: 200 ready, 300 and above on a machine (setup 3xx, production 4xx), 900 and above done
    private const int JobStateReady = 200;
    private const int JobStateSetup = 300;
    private const int JobStateDone = 900;

    // Values of the custom enum EPriority: the platform takes custom enums as integers on write (it rejects the names)
    private const int PriorityMedium = 0;
    private const int PriorityHigh = 1;
    private const int PriorityHighest = 2;

    #endregion Constants

    #region Implementation of TAbstractPipelineOperationScriptObject

    ///<see cref="TAbstractPipelineOperationScriptObject"/>
    protected override async Task<TPipelineOutputJM> runJobAsync(IKernelAccess Kernel,
                                                                 IActivity Activity,
                                                                 TPipelineExecutionContext PipelineContext,
                                                                 CancellationToken Token)
    {
      TPipelineOutputJM Retval = new TPipelineOutputJM();

      try
      {
        if (PipelineContext.TriggerAction != "sync")
        {
          throw new ArgumentException($"Invalid trigger action '{PipelineContext.TriggerAction}'.");
        }

        List<TEntityDataJM> lstInventory = JsonConvert.DeserializeObject<List<TEntityDataJM>>(PipelineContext.DataInput);
        List<TEntityDataJM> lstKnownOrders = lstInventory.Where(Entity => Entity.CollectionId == m_OrderCollectionId).ToList();
        List<TEntityDataJM> lstKnownJobs = lstInventory.Where(Entity => Entity.CollectionId == m_JobCollectionId).ToList();

        Tenant = resolveTenant(Kernel);
        JArray jExcelRows = await readExcelRowsAsync(Kernel, Token).ConfigureAwait(false);

        List<TEntityDataJM> lstChanges = new List<TEntityDataJM>();
        List<TEntityDataJM> lstJobsToStop = new List<TEntityDataJM>();
        List<string> lstLog = new List<string>();
        bool bIsUsable = tryComputeSync(lstKnownOrders, lstKnownJobs, jExcelRows, lstChanges, lstJobsToStop, lstLog);
        foreach (string strLogLine in lstLog)
        {
          logWarning(strLogLine);
        }
        if (!bIsUsable)
        {
          throw new InvalidOperationException("The Excel sheet has no usable row (needs the columns '" + ColumnFa + "' and '" + ColumnMaterial +
                                              "' with values). Sync aborted so that no job is finished by mistake.");
        }

        Retval.Data.AddRange(lstChanges);
        foreach (TEntityDataJM Job in lstJobsToStop)
        {
          stopJob(Kernel, Job);
        }
        writeInfo($"Production order sync: {Retval.Data.Count} change(s), {lstJobsToStop.Count} running job(s) to stop, from {jExcelRows.Count} Excel row(s).");
      }
      catch (Exception Exc) when (Exc.isNotCancelException())
      {
        writeError($"{Exc.Message}\n{Exc.StackTrace}");
        throw;
      }
      return await Task.FromResult(Retval).ConfigureAwait(false);
    }

    #endregion Implementation of TAbstractPipelineOperationScriptObject

    // Name-based ids: a re-run or a concurrent sync addresses the same entity and never creates a second one.
    internal static Guid jobIdOf(string strFa)
    {
      return nameBasedId("ExcelImport.ProductionJob:" + strFa);
    }

    internal static Guid orderIdOf(string strFa)
    {
      return nameBasedId("ExcelImport.ProductionOrder:" + strFa);
    }

    // Computes the changes between the platform's known orders and jobs and the Excel sheet, keyed by FA number
    // (Excel column FA-Nummer, ExternalReference of order and job).
    //  - Only rows with a Material take part. Of rows with the same FA number the first one wins, the others are logged.
    //  - Jobs without ExternalReference (created by hand) are never touched.
    //  - In Excel and not on the platform -> create order and job (job state Ready).
    //  - In Excel and on the platform -> update the fields of order and job. State and workplace of the job are not
    //    touched; the quantity only while the job is not on a machine (state below 300), because the machine keeps the
    //    quantity it got at the start. A job that is Done (900 and above) stays Done, the order is not reopened.
    //  - On the platform only -> job not on a machine (state below 300): state Done. A job on a machine (300 to 899) goes to
    //    lstJobsToStop: the caller stops it with the stop action so that the machine agent clears its current job.
    //    A finished job leaves its order untouched.
    // An empty sheet, a sheet without the column FA-Nummer or a sheet in which no row has both FA-Nummer and Material
    // returns false and no change at all, so a broken export can never finish every job. Problems are appended to lstLog.
    internal bool tryComputeSync(List<TEntityDataJM> lstKnownOrders,
                                 List<TEntityDataJM> lstKnownJobs,
                                 JArray jExcelRows,
                                 List<TEntityDataJM> lstChanges,
                                 List<TEntityDataJM> lstJobsToStop,
                                 List<string> lstLog)
    {
      bool bRetval = false;

      List<JObject> lstRows = jExcelRows.Children<JObject>().ToList();
      if (lstRows.Any(Row => Row.Property(ColumnFa) != null))
      {
        Dictionary<string, TEntityDataJM> dicJobByFa = new Dictionary<string, TEntityDataJM>();
        foreach (TEntityDataJM Job in lstKnownJobs)
        {
          string strFa = Job.readFieldStringValue("ExternalReference", "").Trim();
          if (strFa.Length > 0 && !dicJobByFa.TryAdd(strFa, Job))
          {
            lstLog.Add($"Duplicate job for FA {strFa}: extra job {Job.Id} ignored.");
          }
        }
        Dictionary<string, TEntityDataJM> dicOrderByFa = new Dictionary<string, TEntityDataJM>();
        foreach (TEntityDataJM Order in lstKnownOrders)
        {
          string strFa = Order.readFieldStringValue("ExternalReference", "").Trim();
          if (strFa.Length > 0)
          {
            dicOrderByFa.TryAdd(strFa, Order);
          }
        }

        HashSet<string> setExcelFas = new HashSet<string>();
        foreach (JObject jRow in lstRows)
        {
          string strFa = readText(jRow, ColumnFa);
          if (strFa.Length > 0 && readText(jRow, ColumnMaterial).Length > 0)
          {
            if (setExcelFas.Add(strFa))
            {
              dicJobByFa.TryGetValue(strFa, out TEntityDataJM nKnownJob);
              dicOrderByFa.TryGetValue(strFa, out TEntityDataJM nKnownOrder);
              // Done stays Done, the order is not reopened
              if (nKnownJob == null || nKnownJob.readField<int>("State", 0) < JobStateDone)
              {
                lstChanges.Add(createOrderChange(jRow, strFa, nKnownOrder, nKnownJob, lstLog));
              }
            }
            else
            {
              lstLog.Add($"Duplicate Excel row for FA {strFa} ignored.");
            }
          }
        }

        bRetval = setExcelFas.Count > 0;
        if (bRetval)
        {
          addVanishedJobs(dicJobByFa, setExcelFas, lstChanges, lstJobsToStop);
        }
        else
        {
          lstLog.Add($"No Excel row has both '{ColumnFa}' and '{ColumnMaterial}'; sync aborted without any change.");
          lstChanges.Clear();
        }
      }
      return bRetval;
    }

    /// <summary>
    /// Tenant of the platform for the agent commands, read from the device property PlatformTenant
    /// </summary>
    protected string Tenant { get; private set; } = DefaultTenant;

    /// <summary>
    /// Executes a platform action over the shared node space (agent command, REST entities/executeaction)
    /// </summary>
    /// <param name="Kernel">kernel access</param>
    /// <param name="strRequest">request as JSON</param>
    /// <returns>response as JSON</returns>
    protected virtual string executeAction(IKernelAccess Kernel, string strRequest)
    {
      TCommandArgs Arguments = new TCommandArgs();
      Arguments.Input["Tenant"] = Tenant;
      Arguments.Input["Request"] = strRequest;
      TCommandResult Result = TCommandHelper.call(Kernel.NodeSpace, Guid.Parse(ExecuteActionCommandId), Arguments);
      if (Result.State != EProcessingState.Good)
      {
        throw new InvalidOperationException($"Command '{ExecuteActionCommandId}' failed: {Result.State} {Result.ErrorMessage}");
      }
      return Arguments.getOutputArgument<string>("Response", "");
    }

    // Reads the sheet through the runtime FileReader's xlsx: addressing. A bare 'xlsx:$.Tabelle1'
    // address (no row/column suffix) resolves to the whole sheet as one JSON array.
    // bInvokeReadCommand forces a fresh read from the driver rather than a possibly-stale cached value.
    // The device is found by its property Type = "ProductionOrderReader", not by its id, which differs per installation.
    protected virtual Task<JArray> readExcelRowsAsync(IKernelAccess Kernel, CancellationToken Token)
    {
      IGroupRelation nDevice = Kernel.NodeSpace.queryNode(Node => Node is IGroupRelation &&
                                                                  Node.hasProperty("Type", ProductionOrderReaderDeviceType)) as IGroupRelation;
      if (nDevice == null)
      {
        throw new InvalidOperationException($"No device with Type '{ProductionOrderReaderDeviceType}' found.");
      }

      INode nNode = nDevice.queryNode(Node => Node.Name == SheetDataNodeName && Node is IDataNode<string>);
      if (nNode == null)
      {
        throw new InvalidOperationException($"Data node '{SheetDataNodeName}' not found on device '{nDevice.Name}'.");
      }

      IDataNode<string> DataNode = (IDataNode<string>)nNode;
      EDataState eState = DataNode.requestValue(out string strSheetJson, true);
      if (eState != EDataState.Good)
      {
        throw new InvalidOperationException($"Could not read Excel sheet data. State = '{eState}'.");
      }

      // DateParseHandling.None keeps ISO date text as text
      using (JsonTextReader Reader = new JsonTextReader(new System.IO.StringReader(strSheetJson)) { DateParseHandling = DateParseHandling.None })
      {
        return Task.FromResult(JArray.Load(Reader));
      }
    }

    /// <summary>
    /// Reads the property PlatformTenant of the Excel reader device
    /// </summary>
    /// <param name="Kernel">kernel access</param>
    /// <returns>the tenant, or null when the device has no such property</returns>
    protected virtual string readTenantProperty(IKernelAccess Kernel)
    {
      INode nDevice = Kernel.NodeSpace.queryNode(Node => Node is IGroupRelation && Node.hasProperty(TenantProperty));
      return nDevice != null ? nDevice.getProperty<string>(TenantProperty) : null;
    }

    // The jobs of the platform whose FA number is not in the sheet any more: a job not on a machine (below 300) is set to
    // Done, a job on a machine (300 to 899) is stopped by the caller. A job that is Done (900 and above) is left alone.
    private void addVanishedJobs(Dictionary<string, TEntityDataJM> dicJobByFa,
                                 HashSet<string> setExcelFas,
                                 List<TEntityDataJM> lstChanges,
                                 List<TEntityDataJM> lstJobsToStop)
    {
      foreach (KeyValuePair<string, TEntityDataJM> Entry in dicJobByFa)
      {
        int iState = Entry.Value.readField<int>("State", 0);
        if (!setExcelFas.Contains(Entry.Key) && iState < JobStateDone)
        {
          if (iState >= JobStateSetup)
          {
            lstJobsToStop.Add(Entry.Value);
          }
          else
          {
            TEntityDataJM Done = new TEntityDataJM() { Id = Entry.Value.Id, CollectionId = m_JobCollectionId };
            Done.Fields["State"] = JobStateDone;
            lstChanges.Add(Done);
          }
        }
      }
    }

    // The order of one Excel row with its job inside the child list Jobs. The order id is the order of the known job, else
    // the known order of the FA number, else the name-based id of the FA number.
    private TEntityDataJM createOrderChange(JObject jRow, string strFa, TEntityDataJM nKnownOrder, TEntityDataJM nKnownJob, List<string> lstLog)
    {
      string strStep = readText(jRow, ColumnStep);
      double? nfQuantity = parseNumber(readText(jRow, ColumnQuantity), ColumnQuantity, strFa, lstLog);
      string strStartDate = parseExcelDate(readText(jRow, ColumnStartDate), strFa, lstLog);
      // A job on a machine keeps its quantity: the machine agent keeps the quantity it got at the start
      bool bIsQuantityWritten = nfQuantity.HasValue &&
                                (nKnownJob == null || nKnownJob.readField<int>("State", 0) < JobStateSetup);

      // The order is written also when only its job is known: a sync whose orders the platform rejected must repair them
      Guid OrderId = orderIdOf(strFa);
      if (nKnownJob != null &&
          Guid.TryParse(nKnownJob.readFieldStringValue("ProductionOrder", ""), out Guid KnownJobOrderId) &&
          KnownJobOrderId != Guid.Empty)
      {
        OrderId = KnownJobOrderId;
      }
      else if (nKnownOrder != null)
      {
        OrderId = nKnownOrder.Id;
      }

      TEntityDataJM Retval = new TEntityDataJM() { Id = OrderId, CollectionId = m_OrderCollectionId };
      Retval.Fields["Name"] = strStep;
      Retval.Fields["ExternalReference"] = strFa;
      Retval.Fields["OrderNumber"] = strFa;
      if (bIsQuantityWritten)
      {
        Retval.Fields["TotalQuantity"] = nfQuantity.Value;
      }
      Retval.Fields["Priority"] = mapPriority(jRow);

      TEntityDataJM JobChange = new TEntityDataJM() { Id = nKnownJob != null ? nKnownJob.Id : jobIdOf(strFa), CollectionId = m_JobCollectionId };
      JobChange.Fields["Name"] = strStep;
      JobChange.Fields["ExternalReference"] = strFa;
      if (bIsQuantityWritten)
      {
        JobChange.Fields["TotalQuantity"] = nfQuantity.Value;
      }
      if (strStartDate.Length > 0)
      {
        JobChange.Fields["SetStartDate"] = strStartDate;
      }
      JobChange.Fields["ProductionOrder"] = OrderId;
      if (nKnownJob == null)
      {
        JobChange.Fields["State"] = JobStateReady;
        JobChange.Fields["Sequence"] = 1;
      }
      // Jobs is a child list of ProductionOrder: the job is imported inside its order, which sets its parent
      // (ProductionOrder is read-only) and scopes the unique Sequence to the order
      Retval.Fields["Jobs"] = new List<TEntityDataJM> { JobChange };
      return Retval;
    }

    private static bool isOne(string strValue)
    {
      return double.TryParse(strValue, NumberStyles.Float, CultureInfo.InvariantCulture, out double fValue) && fValue == 1.0;
    }

    private static bool isTrue(string strValue)
    {
      return strValue.Equals("True", StringComparison.OrdinalIgnoreCase) || isOne(strValue);
    }

    // The pipeline log has no warning level (writeInfo, writeError, writeDebug)
    private void logWarning(string strMessage)
    {
      writeError("Warning: " + strMessage);
    }

    // Express = True (the FileReader delivers boolean cells as True/False) or 1 gives Highest; otherwise Priorität (FA) = 1 gives High; everything else Medium.
    private static int mapPriority(JObject jRow)
    {
      int iRetval = PriorityMedium;
      if (isTrue(readText(jRow, ColumnExpress)))
      {
        iRetval = PriorityHighest;
      }
      else if (isOne(readText(jRow, ColumnPriority)))
      {
        iRetval = PriorityHigh;
      }
      return iRetval;
    }

    private static Guid nameBasedId(string strName)
    {
      Guid Retval;
      using (MD5 Md5 = MD5.Create())
      {
        Retval = new Guid(Md5.ComputeHash(Encoding.UTF8.GetBytes(strName)));
      }
      return Retval;
    }

    // The date as ISO text: an Excel serial number (base 1899-12-30) is converted, ISO text is passed unchanged,
    // anything else is not written and logged. An empty cell gives an empty text.
    private static string parseExcelDate(string strRaw, string strFa, List<string> lstLog)
    {
      string strRetval = "";
      if (strRaw.Length > 0)
      {
        if (System.Text.RegularExpressions.Regex.IsMatch(strRaw, @"^\d{4}-\d{2}-\d{2}") &&
            DateTime.TryParse(strRaw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out _))
        {
          strRetval = strRaw;
        }
        else if (double.TryParse(strRaw, NumberStyles.Float, CultureInfo.InvariantCulture, out double fSerial) && fSerial >= 1 && fSerial < 2958466)
        {
          strRetval = DateTime.FromOADate(fSerial).ToString("o", CultureInfo.InvariantCulture);
        }
        else
        {
          lstLog.Add($"FA {strFa}: {ColumnStartDate} '{strRaw}' is not a date, SetStartDate not written.");
        }
      }
      return strRetval;
    }

    // A number cell arrives as invariant text (1234.5). Text with a comma or another separator is ambiguous (1,000 can be
    // a thousand or one) and is therefore logged and not written.
    private static double? parseNumber(string strRaw, string strColumn, string strFa, List<string> lstLog)
    {
      double? nfRetval = null;
      if (strRaw.Length > 0)
      {
        if (double.TryParse(strRaw, NumberStyles.Float, CultureInfo.InvariantCulture, out double fValue) && fValue >= 0.0)
        {
          nfRetval = fValue;
        }
        else
        {
          lstLog.Add($"FA {strFa}: {strColumn} '{strRaw}' is not a number, not written.");
        }
      }
      return nfRetval;
    }

    private static string readText(JObject jRow, string strColumn)
    {
      return ((string)jRow[strColumn] ?? "").Trim();
    }

    private string resolveTenant(IKernelAccess Kernel)
    {
      string strRetval = readTenantProperty(Kernel);
      if (string.IsNullOrWhiteSpace(strRetval))
      {
        strRetval = DefaultTenant;
        logWarning($"No device with the property '{TenantProperty}' found; the tenant '{DefaultTenant}' is used.");
      }
      return strRetval;
    }

    // Stops a job on its machine with the standard stop action of ProductionJob. If that fails (machine agent down), the job
    // stays open, a warning is logged and the next sync tries again.
    private void stopJob(IKernelAccess Kernel, TEntityDataJM Job)
    {
      string strWorkplaceId = Job.readFieldStringValue("WorkplaceId", "");
      if (!Guid.TryParse(strWorkplaceId, out Guid WorkplaceId) || WorkplaceId == Guid.Empty)
      {
        logWarning($"Job {Job.Id} is not in the Excel sheet any more but has no WorkplaceId; not stopped.");
      }
      else
      {
        JObject Request = new JObject
        {
          ["actionName"] = "stop",
          ["collectionId"] = m_JobCollectionId.ToString(),
          ["entityIds"] = new JArray(Job.Id.ToString()),
          ["argumentValues"] = new JObject
          {
            ["collectionId"] = m_JobCollectionId.ToString(),
            ["id"] = Job.Id.ToString(),
            ["fields"] = new JObject { ["WorkplaceId"] = WorkplaceId.ToString(), ["CorrectQuantity"] = false },
          },
        };
        try
        {
          string strResponse = executeAction(Kernel, Request.ToString(Formatting.None));
          JObject Response = JObject.Parse(string.IsNullOrEmpty(strResponse) ? "{}" : strResponse);
          string strState = Response.Value<string>("state") ?? "";
          if (strState != "Succeeded")
          {
            logWarning($"Stop of job {Job.Id} on workplace {WorkplaceId} failed: {strState} {Response.Value<string>("reason")}. The next sync tries again.");
          }
        }
        catch (Exception Exc) when (Exc.isNotCancelException())
        {
          logWarning($"Stop of job {Job.Id} on workplace {WorkplaceId} failed: {Exc.Message}. The next sync tries again.");
        }
      }
    }

    private static readonly Guid m_JobCollectionId = Guid.Parse("3d68fc06-56b6-4c59-9658-0377dfdfdf9c");

    private static readonly Guid m_OrderCollectionId = Guid.Parse("0d693d2b-707c-41a2-9d24-1493c53635ca");
  }
}
