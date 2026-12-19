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
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Maintenance.Agents.Tests
{
  /// <summary>
  /// Tests the actual start a confirmed start of a maintenance job writes back (CEG-19248): the start action no longer
  /// sets StartDate before the pipeline, the agent takes the RunningSince of the start while the job has not counted any
  /// time yet. The job data is read the way the agent reads the data input of Pipeline.MaintenanceJob.Start.
  /// </summary>
  [TestClass]
  public class MaintenanceJobStartTests
  {
    [TestMethod]
    public void test_DayPrefixedDuration_KeepsItsStartDate()
    {
      TEntityDataJM JobData = readDataInput("\"RunningSince\": \"2026-12-19T21:04:15.1015840\", \"Duration\": \"1.02:03:04\"");

      bool bResult = TMaintenanceJobOperation.tryGetStartDate(JobData, out DateTime _);

      Assert.IsFalse(bResult);
    }

    [TestMethod]
    public void test_EmptyDuration_CountsAsZero()
    {
      TEntityDataJM JobData = readDataInput("\"RunningSince\": \"2026-12-19T21:04:15.1015840\", \"Duration\": \"\"");

      bool bResult = TMaintenanceJobOperation.tryGetStartDate(JobData, out DateTime StartDate);

      Assert.IsTrue(bResult);
      Assert.AreEqual(new DateTime(2026, 12, 19, 21, 4, 15, DateTimeKind.Utc).AddTicks(1015840), StartDate);
    }

    [TestMethod]
    public void test_EmptyRunningSince_SetsNoStartDate()
    {
      TEntityDataJM JobData = readDataInput("\"RunningSince\": \"\", \"Duration\": \"00:00:00\"");

      bool bResult = TMaintenanceJobOperation.tryGetStartDate(JobData, out DateTime _);

      Assert.IsFalse(bResult);
    }

    [TestMethod]
    public void test_FirstStart_TakesRunningSinceAsUtc()
    {
      TEntityDataJM JobData = readDataInput("\"RunningSince\": \"2026-12-19T21:04:15.1015840\", \"Duration\": \"00:00:00\"");

      bool bResult = TMaintenanceJobOperation.tryGetStartDate(JobData, out DateTime StartDate);

      Assert.IsTrue(bResult);
      Assert.AreEqual(new DateTime(2026, 12, 19, 21, 4, 15, DateTimeKind.Utc).AddTicks(1015840), StartDate);
      Assert.AreEqual(DateTimeKind.Utc, StartDate.Kind);
    }

    [TestMethod]
    public void test_JobWithCountedTime_KeepsItsStartDate()
    {
      TEntityDataJM JobData = readDataInput("\"RunningSince\": \"2026-12-19T21:04:15.1015840\", \"Duration\": \"00:01:49.2416367\"");

      bool bResult = TMaintenanceJobOperation.tryGetStartDate(JobData, out DateTime StartDate);

      Assert.IsFalse(bResult);
      Assert.AreEqual(default(DateTime), StartDate);
    }

    [TestMethod]
    public void test_NullDuration_CountsAsZero()
    {
      TEntityDataJM JobData = readDataInput("\"RunningSince\": \"2026-12-19T21:04:15.1015840\", \"Duration\": null");

      bool bResult = TMaintenanceJobOperation.tryGetStartDate(JobData, out DateTime _);

      Assert.IsTrue(bResult);
    }

    [TestMethod]
    public void test_OldDataInputWithoutFields_SetsNoStartDate()
    {
      TEntityDataJM JobData = readDataInput("\"ProductionState\": 200");

      bool bResult = TMaintenanceJobOperation.tryGetStartDate(JobData, out DateTime _);

      Assert.IsFalse(bResult);
    }

    [TestMethod]
    public void test_RunningSinceWithOffset_IsConvertedToUtc()
    {
      TEntityDataJM JobData = readDataInput("\"RunningSince\": \"2026-12-19T22:04:15+01:00\", \"Duration\": \"00:00:00\"");

      bool bResult = TMaintenanceJobOperation.tryGetStartDate(JobData, out DateTime StartDate);

      Assert.IsTrue(bResult);
      Assert.AreEqual(new DateTime(2026, 12, 19, 21, 4, 15, DateTimeKind.Utc), StartDate);
      Assert.AreEqual(DateTimeKind.Utc, StartDate.Kind);
    }

    [TestMethod]
    public void test_StringValues_AreReadInvariant()
    {
      TEntityDataJM JobData = new TEntityDataJM() { Id = Guid.NewGuid() };
      JobData.Fields["RunningSince"] = "2026-12-19T21:04:15.1015840";
      JobData.Fields["Duration"] = "00:00:00";

      bool bResult = TMaintenanceJobOperation.tryGetStartDate(JobData, out DateTime StartDate);

      Assert.IsTrue(bResult);
      Assert.AreEqual(21, StartDate.Hour);
      Assert.AreEqual(DateTimeKind.Utc, StartDate.Kind);
    }

    [TestMethod]
    public void test_UnsetRunningSince_SetsNoStartDate()
    {
      TEntityDataJM JobData = readDataInput("\"RunningSince\": \"0001-01-01T00:00:00.0000000\", \"Duration\": \"00:00:00\"");

      bool bResult = TMaintenanceJobOperation.tryGetStartDate(JobData, out DateTime _);

      Assert.IsFalse(bResult);
    }

    //Reads one job of the data input like the agent does (JsonConvert into a list of TEntityDataJM)
    private static TEntityDataJM readDataInput(string strFields)
    {
      string strDataInput = "[ { \"CollectionId\": \"b42394d1-130a-485c-8a7e-7bfd82396a08\", " +
                            "\"Id\": \"62a9d53c-0000-0000-0000-000000000001\", " +
                            "\"Fields\": { \"Name\": \"Job\", " + strFields + " } } ]";
      List<TEntityDataJM> lstJobs = JsonConvert.DeserializeObject<List<TEntityDataJM>>(strDataInput);
      return lstJobs.First();
    }
  }
}
