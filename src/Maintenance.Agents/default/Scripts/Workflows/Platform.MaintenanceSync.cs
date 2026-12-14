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
using HumanOS.PeMiL.PlatformBinding.JsonModels;
using HumanOS.PeMiL.PlatformBinding.Pipelines;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using HumanOS.Kernel.DataModel;
using HumanOS.Kernel.DataModel.Space;

namespace HumanOS.IoT.Designer.Library.Scripts
{
  /// <summary>
  /// Reconciles a maintenance-order Excel sheet against the platform's known MaintenanceJob records.
  /// Triggered on the MaintenanceJob "sync" action.
  /// </summary>
  public class TMaintenanceSyncOperation : TAbstractPipelineOperationScriptObject
  {
    #region Constants

    // Value of the device property "Type" that marks the Excel reader device; the device id differs per installation.
    private const string ExcelReaderDeviceType = "ExcelReader";

    private const int JobStateDone = 900;

    // Job states below JobStateSetup (300) are not started: 0 is not ready, 200 is ready (start date reached).
    private const int JobStateSetup = 300;

    private const string SheetDataNodeName = "SheetData";

    #endregion Constants

    #region Implementation of TAbstractPipelineOperationScriptObject

    ///<see cref="TAbstractPipelineOperationScriptObject"/>
    protected override async Task<TPipelineOutputJM> runJobAsync(IKernelAccess Kernel,
                                                                 IActivity Activity,
                                                                 TPipelineExecutionContext PipelineContext,
                                                                 CancellationToken Token)
    {
      TMaintenanceSyncOutput Retval = new TMaintenanceSyncOutput();

      try
      {
        if (PipelineContext.TriggerAction != "sync")
        {
          throw new ArgumentException($"Invalid trigger action '{PipelineContext.TriggerAction}'.");
        }

        List<TEntityDataJM> lstInventory = JsonConvert.DeserializeObject<List<TEntityDataJM>>(PipelineContext.DataInput);
        List<TEntityDataJM> lstKnownJobs = lstInventory.Where(Entity => Entity.CollectionId == m_MaintenanceJobCollectionId).ToList();
        List<TEntityDataJM> lstComponents = lstInventory.Where(Entity => Entity.CollectionId == m_FacilityComponentCollectionId).ToList();

        JArray jExcelRows = await readExcelRowsAsync(Kernel, Token).ConfigureAwait(false);

        TMaintenanceSyncResult Result = computeDiff(lstKnownJobs, lstComponents, jExcelRows);
        Retval.Data.AddRange(Result.Changes);
        Retval.Summary = Result.getSummary();
        foreach (string strInfo in Result.Infos)
        {
          writeInfo(strInfo);
        }
        foreach (string strWarning in Result.Warnings)
        {
          writeWarning(strWarning);
        }
        writeInfo($"Maintenance sync: {Result.Changes.Count} MaintenanceJob change(s) from {jExcelRows.Count} Excel row(s), {Result.DroppedCount} dropped.");

        // A dropped row is a defect of the Excel file, not of the sync. The error channel ends the job as failed without an exception:
        // the workflow goes on, the output above is still imported and the pipeline ends "completed with errors" (yellow).
        if (Result.hasWarnings())
        {
          Activity.Context.setValue($"{Activity.Name}:Error", Retval.Summary);
        }
      }
      catch (Exception Exc) when (Exc.isNotCancelException())
      {
        writeError($"{Exc.Message}\n{Exc.StackTrace}");
        throw;
      }
      return await Task.FromResult(Retval).ConfigureAwait(false);
    }

    #endregion Implementation of TAbstractPipelineOperationScriptObject

    // Name shown in the job list: "<order>/<operation> <short text of the operation>"; without a short text the order description follows.
    internal static string buildJobName(string strOrder, string strOperation, string strShortText, string strDescription)
    {
      string strDetail = strShortText.Length > 0 ? strShortText : strDescription;
      return strDetail.Length > 0 ? $"{strOrder}/{strOperation} {strDetail}" : $"{strOrder}/{strOperation}";
    }

    // Computes the three-way diff between the platform's known MaintenanceJob inventory and the
    // Excel sheet, keyed by OrderNumber + Operation (Excel columns Auftrag + Vorgang).
    //  - Only jobs with an order number and an operation take part, and only jobs that do not belong to a
    //    maintenance task (MaintenanceTaskId empty): the jobs generated from the maintenance schedule are
    //    never touched. Every other job with an order number and an operation (also one created by hand) belongs to the sync.
    //  - Jobs that are done or cancelled are final: a matching Excel row is ignored (logged), a missing one
    //    does not cancel them again, and a cancelled job is never reactivated.
    //  - In Excel and platform -> patch Name, OrderDescription and, when Erfassungsdatum is a date, EntryDate. A job that is
    //    not started (State below 300) also gets SetStartDate (the date), DueDate (end of that month) and SetDuration from Istarbeit
    //    when it is a usable number; the planning of a started job is left alone. FacilityComponentId cannot be changed
    //    after create, so an Equipment that now belongs to another component is only logged.
    //  - In Excel only -> create (with FacilityComponentId and WorkplaceId of the component), but only if the equipment
    //    resolves to a FacilityComponent with a workplace.
    //  - On the platform only -> soft-delete via IsCancelled, but only while the job is not started (State below 300) and only
    //    when no row was skipped for a missing Auftrag/Vorgang: such a row may be the one of the job, and a cancelled job is never
    //    reactivated, so the jobs are kept and a warning names them;
    //    a job that was started or paused is left alone and logged.
    //  - A job is only updated when a value differs from the stored one: a run over an unchanged sheet writes nothing.
    // The result counts what was created, changed and cancelled. A row that produced nothing and is a defect of the Excel
    // file (no Auftrag/Vorgang, a second row of the same order operation, no usable FacilityComponent for the Equipment) is
    // dropped: it is counted and named in the warnings. Everything else that is only worth knowing goes to the infos.
    // A sheet without a single usable row throws, so an empty or half-written file can never cancel every job.
    internal static TMaintenanceSyncResult computeDiff(List<TEntityDataJM> lstKnownJobs, List<TEntityDataJM> lstComponents, JArray jExcelRows)
    {
      TMaintenanceSyncResult Retval = new TMaintenanceSyncResult();

      Dictionary<string, TEntityDataJM> dicActiveByKey = new Dictionary<string, TEntityDataJM>();
      Dictionary<string, string> dicFinalStateByKey = new Dictionary<string, string>();
      foreach (TEntityDataJM Job in lstKnownJobs)
      {
        string strOrderNumber = Job.readFieldStringValue("OrderNumber", "").Trim();
        string strOperation = Job.readFieldStringValue("Operation", "").Trim();
        if (strOrderNumber.Length > 0 && strOperation.Length > 0)
        {
          string strKey = getExternalKey(strOrderNumber, strOperation);
          bool bDone = Job.readField<int>("State", 0) == JobStateDone;
          bool bCancelled = Job.readField<bool>("IsCancelled", false);
          bool bOfMaintenanceTask = Guid.TryParse(Job.readFieldStringValue("MaintenanceTaskId", ""), out Guid MaintenanceTaskId) && MaintenanceTaskId != Guid.Empty;
          if (bOfMaintenanceTask || bDone || bCancelled)
          {
            dicFinalStateByKey.TryAdd(strKey, bOfMaintenanceTask ? "of a maintenance task" : bDone ? "done" : "cancelled");
          }
          else if (!dicActiveByKey.TryAdd(strKey, Job))
          {
            Retval.Infos.Add($"Duplicate active job for {strKey}: extra job {Job.Id} ignored.");
          }
        }
      }

      Dictionary<string, Guid> dicComponentByEquipment = new Dictionary<string, Guid>();
      Dictionary<string, Guid> dicWorkplaceByEquipment = new Dictionary<string, Guid>();
      foreach (TEntityDataJM Component in lstComponents)
      {
        string strInventoryNumber = Component.readFieldStringValue("InventoryNumber", "").Trim();
        if (strInventoryNumber.Length > 0)
        {
          if (Guid.TryParse(Component.readFieldStringValue("WorkplaceId", ""), out Guid WorkplaceId) && WorkplaceId != Guid.Empty)
          {
            if (dicWorkplaceByEquipment.TryAdd(strInventoryNumber, WorkplaceId))
            {
              dicComponentByEquipment.Add(strInventoryNumber, Component.Id);
            }
            else
            {
              Retval.Infos.Add($"Duplicate InventoryNumber '{strInventoryNumber}': first component kept.");
            }
          }
          else
          {
            Retval.Infos.Add($"FacilityComponent {Component.Id} ('{strInventoryNumber}') has no valid WorkplaceId and is ignored.");
          }
        }
      }

      HashSet<string> setExcelKeys = new HashSet<string>();
      int iValidRows = 0;
      int iRowsWithoutKey = 0;
      foreach (JObject jRow in jExcelRows.Children<JObject>())
      {
        string strAuftrag = readText(jRow, "Auftrag");
        string strVorgang = readText(jRow, "Vorgang");

        if (isBlankRow(jRow))
        {
          //A formatted empty row at the end of a sheet is no data: it is neither a job nor a dropped row
        }
        else if (strAuftrag.Length == 0 || strVorgang.Length == 0)
        {
          iRowsWithoutKey++;
          Retval.addDropped($"Skipped row without Auftrag/Vorgang: {jRow.ToString(Formatting.None)}");
        }
        else
        {
          iValidRows++;
          string strKey = getExternalKey(strAuftrag, strVorgang);
          if (!setExcelKeys.Add(strKey))
          {
            Retval.addDropped($"Duplicate Excel row for {strKey} ignored.");
          }
          else
          {
            string strEntryDate = normalizeEntryDate(readText(jRow, "Erfassungsdatum"), strKey, Retval.Infos);
            string strDueDate = getEndOfMonth(strEntryDate);
            string strDescription = readText(jRow, "Auftrag Bezeichnung");
            string strName = buildJobName(strAuftrag, strVorgang, readText(jRow, "Kurztext"), strDescription);
            string strDuration = parseDuration(readText(jRow, "Istarbeit"), readText(jRow, "Einheit Arbeit"), strKey, Retval.Infos);
            string strEquipment = readText(jRow, "Equipment");

            if (dicActiveByKey.TryGetValue(strKey, out TEntityDataJM Known))
            {
              bool bNotStarted = Known.readField<int>("State", 0) < JobStateSetup;
              TEntityDataJM Update = new TEntityDataJM() { Id = Known.Id, CollectionId = m_MaintenanceJobCollectionId };
              Update.Fields["Name"] = strName;
              if (strEntryDate.Length > 0)
              {
                Update.Fields["EntryDate"] = strEntryDate;
                if (bNotStarted)
                {
                  Update.Fields["SetStartDate"] = strEntryDate;
                  Update.Fields["DueDate"] = strDueDate;
                }
              }
              Update.Fields["OrderDescription"] = strDescription;
              if (bNotStarted && strDuration.Length > 0)
              {
                Update.Fields["SetDuration"] = strDuration;
              }
              if (removeUnchangedFields(Update, Known))
              {
                Retval.Changes.Add(Update);
                Retval.UpdatedCount++;
              }

              if (Guid.TryParse(Known.readFieldStringValue("FacilityComponentId", ""), out Guid KnownComponentId) &&
                  dicComponentByEquipment.TryGetValue(strEquipment, out Guid ExcelComponentId) &&
                  KnownComponentId != ExcelComponentId)
              {
                Retval.Infos.Add($"Order {strKey}: Equipment '{strEquipment}' belongs to another facility component than job {Known.Id}; the job keeps its workplace.");
              }
            }
            else if (dicFinalStateByKey.TryGetValue(strKey, out string strFinalState))
            {
              Retval.Infos.Add($"Order {strKey} is {strFinalState}; row ignored.");
            }
            else if (strEquipment.Length > 0 && dicWorkplaceByEquipment.TryGetValue(strEquipment, out Guid WorkplaceId))
            {
              TEntityDataJM Create = new TEntityDataJM() { Id = Guid.Empty, CollectionId = m_MaintenanceJobCollectionId };
              Create.Fields["Name"] = strName;
              Create.Fields["OrderNumber"] = strAuftrag;
              Create.Fields["Operation"] = strVorgang;
              Create.Fields["OrderDescription"] = strDescription;
              if (strEntryDate.Length > 0)
              {
                Create.Fields["EntryDate"] = strEntryDate;
                Create.Fields["SetStartDate"] = strEntryDate;
                Create.Fields["DueDate"] = strDueDate;
              }
              if (strDuration.Length > 0)
              {
                Create.Fields["SetDuration"] = strDuration;
              }
              Create.Fields["IsCancelled"] = false;
              Create.Fields["FacilityComponentId"] = dicComponentByEquipment[strEquipment];
              Create.Fields["WorkplaceId"] = WorkplaceId;
              Retval.Changes.Add(Create);
              Retval.CreatedCount++;
            }
            else
            {
              Retval.addDropped($"Dropped order {strKey}: no usable FacilityComponent for equipment number '{strEquipment}'.");
            }
          }
        }
      }

      if (iValidRows == 0)
      {
        throw new InvalidOperationException("The Excel sheet contains no usable data rows. Sync aborted so that no job is cancelled by mistake." + (Retval.Warnings.Count + Retval.Infos.Count > 0 ? " " + string.Join(" | ", Retval.Warnings.Concat(Retval.Infos).Take(5)) : ""));
      }

      List<string> lstKept = new List<string>();
      foreach (KeyValuePair<string, TEntityDataJM> Entry in dicActiveByKey)
      {
        if (!setExcelKeys.Contains(Entry.Key))
        {
          int iState = Entry.Value.readField<int>("State", 0);
          if (iState < JobStateSetup && iRowsWithoutKey > 0)
          {
            lstKept.Add(Entry.Key);
          }
          else if (iState < JobStateSetup)
          {
            TEntityDataJM Cancel = new TEntityDataJM() { Id = Entry.Value.Id, CollectionId = m_MaintenanceJobCollectionId };
            Cancel.Fields["IsCancelled"] = true;
            Retval.Changes.Add(Cancel);
            Retval.CancelledCount++;
          }
          else
          {
            Retval.Infos.Add($"Order {Entry.Key} is no longer in the Excel sheet but already started (State {iState}); not cancelled.");
          }
        }
      }

      if (lstKept.Count > 0)
      {
        Retval.Warnings.Add($"{lstKept.Count} job(s) not cancelled because {iRowsWithoutKey} row(s) without Auftrag/Vorgang were skipped, which may belong to them: {string.Join(", ", lstKept.Take(5))}{(lstKept.Count > 5 ? ", ..." : "")}");
      }

      return Retval;
    }

    // The due date is the last day of the month of the (ISO text) date, at the end of that day, as ISO text without offset
    // like the date itself. An empty date gives an empty text.
    internal static string getEndOfMonth(string strIsoDate)
    {
      string strRetval = "";
      if (strIsoDate.Length > 0 &&
          DateTime.TryParse(strIsoDate, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTime Date))
      {
        DateTime EndOfMonth = new DateTime(Date.Year, Date.Month, DateTime.DaysInMonth(Date.Year, Date.Month), 23, 59, 59);
        strRetval = EndOfMonth.ToString("o", CultureInfo.InvariantCulture);
      }
      return strRetval;
    }

    // True when no cell of the row has a value (a formatted empty row at the end of a sheet)
    internal static bool isBlankRow(JObject jRow)
    {
      return !jRow.Properties().Any(Property => Property.Value.ToString().Trim().Length > 0);
    }

    // True when the stored and the new text of a field mean the same value. Dates are compared as points in time (the platform
    // may hand them out with an offset, the sync writes them without one: both are taken as UTC), durations as time spans.
    internal static bool isSameValue(string strField, string strStored, string strNew)
    {
      bool bRetval = string.Equals(strStored, strNew, StringComparison.Ordinal);
      if (!bRetval)
      {
        if (strField == "EntryDate" || strField == "SetStartDate" || strField == "DueDate")
        {
          bRetval = tryParseUtcDate(strStored, out DateTime StoredDate) &&
                    tryParseUtcDate(strNew, out DateTime NewDate) &&
                    StoredDate == NewDate;
        }
        else if (strField == "SetDuration")
        {
          bRetval = TimeSpan.TryParse(strStored, CultureInfo.InvariantCulture, out TimeSpan StoredSpan) &&
                    TimeSpan.TryParse(strNew, CultureInfo.InvariantCulture, out TimeSpan NewSpan) &&
                    StoredSpan == NewSpan;
        }
      }
      return bRetval;
    }

    // Returns the date as ISO text, or an empty text (date not written) when the cell holds no date.
    // ISO text is passed unchanged, an Excel serial number (date typed into a cell without a date format) is converted,
    // anything else (e.g. a date in a local text format) is not guessed.
    internal static string normalizeEntryDate(string strRaw, string strKey, List<string> lstLog)
    {
      string strRetval = "";
      if (strRaw.Length > 0)
      {
        if (System.Text.RegularExpressions.Regex.IsMatch(strRaw, @"^\d{4}-\d{2}-\d{2}") &&
            DateTime.TryParse(strRaw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out _))
        {
          strRetval = strRaw;
        }
        else if (double.TryParse(strRaw, NumberStyles.Float, CultureInfo.InvariantCulture, out double fSerial) &&
                 fSerial >= 1 && fSerial < 2958466)
        {
          strRetval = DateTime.FromOADate(fSerial).ToString("o", CultureInfo.InvariantCulture);
        }
        else
        {
          lstLog.Add($"Order {strKey}: Erfassungsdatum '{strRaw}' is not a date, EntryDate not written.");
        }
      }
      return strRetval;
    }

    // The set duration of the job is the work of the row (Istarbeit) in the unit of Einheit Arbeit (H, MIN or S; no unit means hours),
    // returned as the TimeSpan text "[d.]hh:mm:ss". An empty work gives an empty text (duration not written); a value that
    // is not a non-negative number or a unit that is not known is not written and logged.
    internal static string parseDuration(string strWork, string strUnit, string strKey, List<string> lstLog)
    {
      string strRetval = "";
      if (strWork.Length > 0)
      {
        string strUpperUnit = strUnit.ToUpperInvariant();
        double fFactorSeconds = strUpperUnit == "H" || strUpperUnit.Length == 0 ? 3600.0 : strUpperUnit == "MIN" ? 60.0 : strUpperUnit == "S" ? 1.0 : 0.0;
        if (fFactorSeconds > 0.0 &&
            double.TryParse(strWork.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double fWork) &&
            fWork >= 0.0 && fWork < 100000.0)
        {
          strRetval = TimeSpan.FromSeconds(Math.Round(fWork * fFactorSeconds)).ToString("c", CultureInfo.InvariantCulture);
        }
        else
        {
          lstLog.Add($"Order {strKey}: Istarbeit '{strWork}' {strUnit} is not a usable duration, SetDuration not written.");
        }
      }
      return strRetval;
    }

    internal static JArray parseSheet(string strSheetJson)
    {
      // DateParseHandling.None keeps ISO date text as text; the default would turn it into a date and (string) would render it as MM/dd/yyyy
      using (JsonTextReader Reader = new JsonTextReader(new System.IO.StringReader(strSheetJson)) { DateParseHandling = DateParseHandling.None })
      {
        return JArray.Load(Reader);
      }
    }

    // Removes the fields of the update that the stored job already holds with the same value. A field the platform did not hand
    // out (an older pipeline template) counts as changed. Returns true when a field is left, that is when the update is a change.
    internal static bool removeUnchangedFields(TEntityDataJM Update, TEntityDataJM Stored)
    {
      foreach (string strField in Update.Fields.Keys.ToList())
      {
        if (Stored.Fields.ContainsKey(strField) &&
            isSameValue(strField, Stored.readFieldStringValue(strField, ""), Update.readFieldStringValue(strField, "")))
        {
          Update.Fields.Remove(strField);
        }
      }
      return Update.Fields.Count > 0;
    }

    private static string getExternalKey(string strOrderNumber, string strOperation)
    {
      return $"{strOrderNumber}|{strOperation}";
    }

    // Reads the sheet through the runtime FileReader's xlsx: addressing. A bare 'xlsx:$.Tabelle1'
    // address (no row/column suffix) resolves to the whole sheet as one JSON array.
    // bInvokeReadCommand forces a fresh read from the driver rather than a possibly-stale cached value.
    // The device is found by its property Type = "ExcelReader", not by its id, which differs per installation.
    private Task<JArray> readExcelRowsAsync(IKernelAccess Kernel, CancellationToken Token)
    {
      IGroupRelation nDevice = Kernel.NodeSpace.queryNode(Node => Node is IGroupRelation &&
                                                                  Node.hasProperty("Type", ExcelReaderDeviceType)) as IGroupRelation;
      if (nDevice == null)
      {
        throw new InvalidOperationException($"No device with Type '{ExcelReaderDeviceType}' found.");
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

      return Task.FromResult(parseSheet(strSheetJson));
    }

    private static string readText(JObject jRow, string strColumn)
    {
      return ((string)jRow[strColumn] ?? "").Trim();
    }

    private static bool tryParseUtcDate(string strDate, out DateTime Date)
    {
      return DateTime.TryParse(strDate,
                               CultureInfo.InvariantCulture,
                               DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal,
                               out Date);
    }

    // Writes a warning line to the gateway log and to the log of the pipeline ("WRN:", like the platform logs it).
    private void writeWarning(string strLog)
    {
      Logger.writeWarning(strLog);
      PipelineLogEntries.AppendLine($"WRN: {strLog}");
    }

    private static readonly Guid m_FacilityComponentCollectionId = Guid.Parse("6ccc7179-9125-4b4b-baa4-9849351c1187");

    private static readonly Guid m_MaintenanceJobCollectionId = Guid.Parse("b42394d1-130a-485c-8a7e-7bfd82396a08");
  }

  /// <summary>
  /// What a run of the Excel sync did: the changes for the platform, their counts, the dropped rows (warnings) and the
  /// remarks (infos).
  /// </summary>
  public sealed class TMaintenanceSyncResult
  {
    /// <summary>
    /// Counts a row that produced nothing and names it in the warnings
    /// </summary>
    public void addDropped(string strWarning)
    {
      DroppedCount++;
      Warnings.Add(strWarning);
    }

    /// <summary>
    /// The result as message text with arguments, translated by the platform: $ExcelImportSummary|new|changed|cancelled|dropped.
    /// The counts are written without a culture, so that no separator leaks into the arguments.
    /// </summary>
    public string getSummary()
    {
      CultureInfo Culture = CultureInfo.InvariantCulture;
      return $"$ExcelImportSummary|{CreatedCount.ToString(Culture)}|{UpdatedCount.ToString(Culture)}|{CancelledCount.ToString(Culture)}|{DroppedCount.ToString(Culture)}";
    }

    /// <summary>
    /// True when a row was dropped: the run is a success with warnings
    /// </summary>
    public bool hasWarnings()
    {
      return DroppedCount > 0;
    }

    /// <summary>
    /// Gets or sets the number of jobs the run cancelled
    /// </summary>
    public int CancelledCount { get; set; }

    /// <summary>
    /// Gets the entities to write: new jobs, changed jobs and cancelled jobs
    /// </summary>
    public List<TEntityDataJM> Changes { get; } = new List<TEntityDataJM>();

    /// <summary>
    /// Gets or sets the number of jobs the run created
    /// </summary>
    public int CreatedCount { get; set; }

    /// <summary>
    /// Gets or sets the number of rows that produced nothing and are a defect of the Excel file
    /// </summary>
    public int DroppedCount { get; set; }

    /// <summary>
    /// Gets the remarks that are no defect of the file
    /// </summary>
    public List<string> Infos { get; } = new List<string>();

    /// <summary>
    /// Gets or sets the number of jobs whose values the run changed
    /// </summary>
    public int UpdatedCount { get; set; }

    /// <summary>
    /// Gets the messages of the dropped rows
    /// </summary>
    public List<string> Warnings { get; } = new List<string>();
  }

  /// <summary>
  /// The output of the sync job: the entities to import and the summary of the run.
  /// The platform reads the summary as the status text of the job.
  /// </summary>
  [System.Runtime.Serialization.DataContract]
  public sealed class TMaintenanceSyncOutput : TPipelineOutputJM
  {
    /// <summary>
    /// Gets or sets the summary of the run as message text
    /// </summary>
    [System.Runtime.Serialization.DataMember]
    public string Summary { get; set; } = "";
  }
}
