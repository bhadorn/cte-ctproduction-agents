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

using HumanOS.IoT.Designer.Library.Scripts;
using HumanOS.PeMiL.PlatformBinding.JsonModels;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Maintenance.Agents.Tests
{
  /// <summary>
  /// Tests the result of the Excel sync of maintenance jobs (CEG-18849): the counts, the warning for dropped rows,
  /// the detection of real changes and the summary text.
  /// </summary>
  [TestClass]
  public class MaintenanceSyncTests
  {
    [TestMethod]
    public void test_AllRowsDropped_CountsDroppedAndHasWarnings()
    {
      JArray jRows = new JArray();
      for (int iIndex = 1; iIndex <= 40; iIndex++)
      {
        jRows.Add(createRow($"{4000 + iIndex}", "0010", "UNKNOWN", "Check"));
      }

      TMaintenanceSyncResult Result = TMaintenanceSyncOperation.computeDiff(new List<TEntityDataJM>(), createComponents(), jRows);

      Assert.AreEqual(40, Result.DroppedCount);
      Assert.AreEqual(0, Result.CreatedCount);
      Assert.AreEqual(0, Result.UpdatedCount);
      Assert.AreEqual(0, Result.CancelledCount);
      Assert.IsTrue(Result.hasWarnings());
      Assert.AreEqual(40, Result.Warnings.Count);
      Assert.AreEqual("$ExcelImportSummary|0|0|0|40", Result.getSummary());
    }

    [TestMethod]
    public void test_BlankRow_IsNeitherJobNorDropped()
    {
      JArray jRows = new JArray { createRow("4001", "0010", "EQ-1", "Check"), new JObject { ["Auftrag"] = "", ["Vorgang"] = "  ", ["Equipment"] = JValue.CreateNull() } };

      TMaintenanceSyncResult Result = TMaintenanceSyncOperation.computeDiff(new List<TEntityDataJM>(), createComponents(), jRows);

      Assert.AreEqual(1, Result.CreatedCount);
      Assert.AreEqual(0, Result.DroppedCount);
      Assert.IsFalse(Result.hasWarnings());
    }

    [TestMethod]
    public void test_ChangedShortText_CountsOneUpdated()
    {
      JArray jRows = new JArray { createRow("4001", "0010", "EQ-1", "Check"), createRow("4001", "0020", "EQ-1", "Lubricate") };
      TMaintenanceSyncResult First = TMaintenanceSyncOperation.computeDiff(new List<TEntityDataJM>(), createComponents(), jRows);
      List<TEntityDataJM> lstStored = First.Changes.Select(Change => createStoredJob(Change)).ToList();
      jRows[1]["Kurztext"] = "Lubricate and clean";

      TMaintenanceSyncResult Second = TMaintenanceSyncOperation.computeDiff(lstStored, createComponents(), jRows);

      Assert.AreEqual(1, Second.UpdatedCount);
      Assert.AreEqual(1, Second.Changes.Count);
      Assert.AreEqual("4001/0020 Lubricate and clean", Second.Changes[0].readFieldStringValue("Name", ""));
      Assert.AreEqual("$ExcelImportSummary|0|1|0|0", Second.getSummary());
    }

    [TestMethod]
    public void test_DuplicateExcelRow_CountsDropped()
    {
      JArray jRows = new JArray { createRow("4001", "0010", "EQ-1", "Check"), createRow("4001", "0010", "EQ-1", "Check again") };

      TMaintenanceSyncResult Result = TMaintenanceSyncOperation.computeDiff(new List<TEntityDataJM>(), createComponents(), jRows);

      Assert.AreEqual(1, Result.CreatedCount);
      Assert.AreEqual(1, Result.DroppedCount);
      Assert.IsTrue(Result.hasWarnings());
    }

    [TestMethod]
    public void test_JobOfMaintenanceTask_IsNeverCancelledOrTouched()
    {
      TEntityDataJM OfTask = createStoredJob(createExpectedCreate("4009", "0010", "Planned"));
      OfTask.Fields["MaintenanceTaskId"] = Guid.NewGuid();
      JArray jRows = new JArray { createRow("4001", "0010", "EQ-1", "Check"), createRow("4009", "0010", "EQ-1", "Planned again") };

      TMaintenanceSyncResult Result = TMaintenanceSyncOperation.computeDiff(new List<TEntityDataJM> { OfTask }, createComponents(), jRows);

      Assert.AreEqual(0, Result.CancelledCount);
      Assert.AreEqual(0, Result.UpdatedCount);
      Assert.AreEqual(1, Result.CreatedCount);
      Assert.AreEqual(0, Result.DroppedCount);
      Assert.IsTrue(Result.Infos.Any(Info => Info.Contains("of a maintenance task")));
    }

    [TestMethod]
    public void test_MissingJobNotStarted_CountsCancelled()
    {
      TEntityDataJM Stored = createStoredJob(createExpectedCreate("4009", "0010", "Gone"));
      JArray jRows = new JArray { createRow("4001", "0010", "EQ-1", "Check") };

      TMaintenanceSyncResult Result = TMaintenanceSyncOperation.computeDiff(new List<TEntityDataJM> { Stored }, createComponents(), jRows);

      Assert.AreEqual(1, Result.CancelledCount);
      Assert.AreEqual(1, Result.CreatedCount);
      Assert.AreEqual("$ExcelImportSummary|1|0|1|0", Result.getSummary());
    }

    /// <summary>
    /// A paused job (State 350 since CEG-18851; before it fell back to Ready) was started: the sync leaves it alone like
    /// a running one. The assertion proves nothing is cancelled and nothing is warned.
    /// </summary>
    [TestMethod]
    public void test_MissingJobPaused_IsInfoAndNotCancelled()
    {
      TEntityDataJM Stored = createStoredJob(createExpectedCreate("4009", "0010", "Paused"));
      Stored.Fields["State"] = 350;
      JArray jRows = new JArray { createRow("4001", "0010", "EQ-1", "Check") };

      TMaintenanceSyncResult Result = TMaintenanceSyncOperation.computeDiff(new List<TEntityDataJM> { Stored }, createComponents(), jRows);

      Assert.AreEqual(0, Result.CancelledCount);
      Assert.IsFalse(Result.hasWarnings());
    }

    [TestMethod]
    public void test_MissingJobStarted_IsInfoAndNotCancelled()
    {
      TEntityDataJM Stored = createStoredJob(createExpectedCreate("4009", "0010", "Running"));
      Stored.Fields["State"] = 400;
      JArray jRows = new JArray { createRow("4001", "0010", "EQ-1", "Check") };

      TMaintenanceSyncResult Result = TMaintenanceSyncOperation.computeDiff(new List<TEntityDataJM> { Stored }, createComponents(), jRows);

      Assert.AreEqual(0, Result.CancelledCount);
      Assert.IsFalse(Result.hasWarnings());
    }

    /// <summary>
    /// A blank row at the end of a sheet is no skipped row: the missing job is cancelled as before. The assertion proves
    /// one job is cancelled and nothing is warned.
    /// </summary>
    [TestMethod]
    public void test_MissingJobWithBlankRow_IsStillCancelled()
    {
      TEntityDataJM Stored = createStoredJob(createExpectedCreate("4009", "0010", "Gone"));
      JArray jRows = new JArray { createRow("4001", "0010", "EQ-1", "Check"), new JObject { ["Auftrag"] = "", ["Vorgang"] = "" } };

      TMaintenanceSyncResult Result = TMaintenanceSyncOperation.computeDiff(new List<TEntityDataJM> { Stored }, createComponents(), jRows);

      Assert.AreEqual(1, Result.CancelledCount);
      Assert.IsFalse(Result.hasWarnings());
    }

    /// <summary>
    /// Domain rule: a row skipped for a missing operation may be the row of a job, and a cancelled job is never reactivated,
    /// so no job is cancelled in that run; the warning names the job. The assertion proves the job of order 4009 stays.
    /// </summary>
    [TestMethod]
    public void test_MissingJobWithSkippedRowWithoutKey_IsKeptAndWarned()
    {
      TEntityDataJM Stored = createStoredJob(createExpectedCreate("4009", "0010", "Gone"));
      JArray jRows = new JArray { createRow("4001", "0010", "EQ-1", "Check"), createRow("4009", "", "EQ-1", "Operation cell is empty") };

      TMaintenanceSyncResult Result = TMaintenanceSyncOperation.computeDiff(new List<TEntityDataJM> { Stored }, createComponents(), jRows);

      Assert.AreEqual(0, Result.CancelledCount);
      Assert.AreEqual(1, Result.DroppedCount);
      Assert.IsTrue(Result.hasWarnings());
      Assert.IsTrue(Result.Warnings.Any(n => n.Contains("not cancelled") && n.Contains("4009")));
      Assert.IsFalse(Result.Changes.Any(n => n.Id == Stored.Id));
    }

    [TestMethod]
    public void test_NoUsableRow_StillThrows()
    {
      Assert.ThrowsExactly<InvalidOperationException>(() =>
        TMaintenanceSyncOperation.computeDiff(new List<TEntityDataJM>(), createComponents(), new JArray()));
    }

    [TestMethod]
    public void test_OutputWithSummary_SerializesSummaryAndDataLikeTheBaseClass()
    {
      TMaintenanceSyncOutput Output = new TMaintenanceSyncOutput() { Summary = "$ExcelImportSummary|1|0|0|0" };
      Output.Data.Add(createExpectedCreate("4001", "0010", "Check"));

      string strJson = CyberTech.Json.TJsonSerializer.serialize(Output);
      JObject jOutput = JObject.Parse(strJson);

      Assert.AreEqual("$ExcelImportSummary|1|0|0|0", (string)jOutput["Summary"]);
      Assert.AreEqual(1, ((JArray)jOutput["Data"]).Count);
      Assert.IsNotNull(jOutput["Status"]);
    }

    [TestMethod]
    public void test_RowOfDoneJob_IsInfoNotWarning()
    {
      TEntityDataJM Done = createStoredJob(createExpectedCreate("4001", "0010", "Check"));
      Done.Fields["State"] = 900;
      JArray jRows = new JArray { createRow("4001", "0010", "EQ-1", "Check") };

      TMaintenanceSyncResult Result = TMaintenanceSyncOperation.computeDiff(new List<TEntityDataJM> { Done }, createComponents(), jRows);

      Assert.IsFalse(Result.hasWarnings());
      Assert.AreEqual(0, Result.DroppedCount);
      Assert.AreEqual(0, Result.Changes.Count);
      Assert.IsTrue(Result.Infos.Any(Info => Info.Contains("4001|0010")));
    }

    [TestMethod]
    public void test_RowWithKnownEquipment_CountsCreated()
    {
      JArray jRows = new JArray { createRow("4001", "0010", "EQ-1", "Check") };

      TMaintenanceSyncResult Result = TMaintenanceSyncOperation.computeDiff(new List<TEntityDataJM>(), createComponents(), jRows);

      Assert.AreEqual(1, Result.CreatedCount);
      Assert.AreEqual(0, Result.DroppedCount);
      Assert.IsFalse(Result.hasWarnings());
      Assert.AreEqual(1, Result.Changes.Count);
      Assert.AreEqual(Guid.Empty, Result.Changes[0].Id);
      Assert.AreEqual("4001/0010 Check", Result.Changes[0].readFieldStringValue("Name", ""));
    }

    [TestMethod]
    public void test_RowWithoutDate_CreatesJobWithoutDates()
    {
      JArray jRows = new JArray { createRow("4001", "0010", "EQ-1", "Check") };
      jRows[0]["Erfassungsdatum"] = "";

      TMaintenanceSyncResult Result = TMaintenanceSyncOperation.computeDiff(new List<TEntityDataJM>(), createComponents(), jRows);

      Assert.AreEqual(1, Result.CreatedCount);
      Assert.IsFalse(Result.Changes[0].Fields.ContainsKey("EntryDate"));
      Assert.IsFalse(Result.Changes[0].Fields.ContainsKey("DueDate"));
    }

    [TestMethod]
    public void test_RowWithoutOrderOrOperation_CountsDropped()
    {
      JArray jRows = new JArray { createRow("4001", "0010", "EQ-1", "Check"), createRow("", "0020", "EQ-1", "No order") };

      TMaintenanceSyncResult Result = TMaintenanceSyncOperation.computeDiff(new List<TEntityDataJM>(), createComponents(), jRows);

      Assert.AreEqual(1, Result.CreatedCount);
      Assert.AreEqual(1, Result.DroppedCount);
    }

    [TestMethod]
    public void test_SheetWithOnlyBlankRows_StillThrows()
    {
      Assert.ThrowsExactly<InvalidOperationException>(() =>
        TMaintenanceSyncOperation.computeDiff(new List<TEntityDataJM>(), createComponents(), new JArray { new JObject { ["Auftrag"] = "" } }));
    }

    [TestMethod]
    public void test_StartedJob_KeepsItsPlannedDatesAndDuration()
    {
      TEntityDataJM Started = createStoredJob(createExpectedCreate("4001", "0010", "Check"));
      Started.Fields["State"] = 400;
      JArray jRows = new JArray { createRow("4001", "0010", "EQ-1", "Check") };
      jRows[0]["Erfassungsdatum"] = "2026-12-01T00:00:00";
      jRows[0]["Istarbeit"] = "5";
      jRows[0]["Auftrag Bezeichnung"] = "Changed description";

      TMaintenanceSyncResult Result = TMaintenanceSyncOperation.computeDiff(new List<TEntityDataJM> { Started }, createComponents(), jRows);

      Assert.AreEqual(1, Result.UpdatedCount);
      TEntityDataJM Update = Result.Changes[0];
      Assert.IsTrue(Update.Fields.ContainsKey("EntryDate"));
      Assert.IsTrue(Update.Fields.ContainsKey("OrderDescription"));
      Assert.IsFalse(Update.Fields.ContainsKey("SetStartDate"));
      Assert.IsFalse(Update.Fields.ContainsKey("DueDate"));
      Assert.IsFalse(Update.Fields.ContainsKey("SetDuration"));
    }

    [TestMethod]
    public void test_Summary_FormatsInvariantMessage()
    {
      TMaintenanceSyncResult Result = new TMaintenanceSyncResult { CreatedCount = 3, UpdatedCount = 2, CancelledCount = 1, DroppedCount = 0 };

      Assert.AreEqual("$ExcelImportSummary|3|2|1|0", Result.getSummary());
    }

    [TestMethod]
    public void test_SummaryWithLargeCounts_HasNoThousandsSeparator()
    {
      TMaintenanceSyncResult Result = new TMaintenanceSyncResult { CreatedCount = 12345, UpdatedCount = 0, CancelledCount = 0, DroppedCount = 1000000 };

      Assert.AreEqual("$ExcelImportSummary|12345|0|0|1000000", Result.getSummary());
    }

    [TestMethod]
    public void test_UnchangedJob_WritesNoUpdate()
    {
      JArray jRows = new JArray { createRow("4001", "0010", "EQ-1", "Check"), createRow("4001", "0020", "EQ-1", "Lubricate") };
      TMaintenanceSyncResult First = TMaintenanceSyncOperation.computeDiff(new List<TEntityDataJM>(), createComponents(), jRows);
      List<TEntityDataJM> lstStored = First.Changes.Select(Change => createStoredJob(Change)).ToList();

      TMaintenanceSyncResult Second = TMaintenanceSyncOperation.computeDiff(lstStored, createComponents(), jRows);

      Assert.AreEqual(2, First.CreatedCount);
      Assert.AreEqual(0, Second.Changes.Count);
      Assert.AreEqual(0, Second.CreatedCount);
      Assert.AreEqual(0, Second.UpdatedCount);
      Assert.AreEqual(0, Second.CancelledCount);
      Assert.AreEqual(0, Second.DroppedCount);
      Assert.AreEqual("$ExcelImportSummary|0|0|0|0", Second.getSummary());
    }

    [TestMethod]
    public void test_UnchangedJobWithPlatformDateFormat_WritesNoUpdate()
    {
      JArray jRows = new JArray { createRow("4001", "0010", "EQ-1", "Check") };
      TMaintenanceSyncResult First = TMaintenanceSyncOperation.computeDiff(new List<TEntityDataJM>(), createComponents(), jRows);
      TEntityDataJM Stored = createStoredJob(First.Changes[0]);
      Stored.Fields["EntryDate"] = "2026-11-05T00:00:00Z";
      Stored.Fields["SetStartDate"] = "2026-11-05T00:00:00Z";
      Stored.Fields["DueDate"] = "2026-11-30T23:59:59Z";
      Stored.Fields["SetDuration"] = "02:00:00";

      TMaintenanceSyncResult Second = TMaintenanceSyncOperation.computeDiff(new List<TEntityDataJM> { Stored }, createComponents(), jRows);

      Assert.AreEqual(0, Second.UpdatedCount);
    }

    private static List<TEntityDataJM> createComponents()
    {
      TEntityDataJM Component = new TEntityDataJM() { Id = m_Component };
      Component.Fields["InventoryNumber"] = "EQ-1";
      Component.Fields["WorkplaceId"] = m_Workplace;
      return new List<TEntityDataJM> { Component };
    }

    private static TEntityDataJM createExpectedCreate(string strOrder, string strOperation, string strShortText)
    {
      JArray jRows = new JArray { createRow(strOrder, strOperation, "EQ-1", strShortText) };
      return TMaintenanceSyncOperation.computeDiff(new List<TEntityDataJM>(), createComponents(), jRows).Changes[0];
    }

    private static JObject createRow(string strOrder, string strOperation, string strEquipment, string strShortText)
    {
      return new JObject
      {
        ["Auftrag"] = strOrder,
        ["Vorgang"] = strOperation,
        ["Equipment"] = strEquipment,
        ["Kurztext"] = strShortText,
        ["Auftrag Bezeichnung"] = "Order " + strOrder,
        ["Erfassungsdatum"] = "2026-11-05T00:00:00",
        ["Istarbeit"] = "2",
        ["Einheit Arbeit"] = "H"
      };
    }

    // The job as the platform hands it to the script: the values the sync wrote, a new id, not started, no maintenance task.
    private static TEntityDataJM createStoredJob(TEntityDataJM Create)
    {
      TEntityDataJM Retval = new TEntityDataJM() { Id = Guid.NewGuid() };
      foreach (KeyValuePair<string, object> Field in Create.Fields)
      {
        Retval.Fields[Field.Key] = Field.Value;
      }
      Retval.Fields["State"] = 0;
      Retval.Fields["IsCancelled"] = false;
      Retval.Fields["MaintenanceTaskId"] = Guid.Empty;
      Retval.Fields["FacilityComponentId"] = m_Component;
      return Retval;
    }

    private static readonly Guid m_Component = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private static readonly Guid m_Workplace = Guid.Parse("11111111-1111-1111-1111-111111111111");
  }
}
