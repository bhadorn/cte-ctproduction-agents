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
using System;

namespace Maintenance.Agents.Tests
{
  /// <summary>
  /// Tests the job a pause writes back (CEG-18851): a paused maintenance job gets its own state Paused (350) instead of
  /// Ready (200), so the portal no longer shows it as never started, and the Excel sync, the timeline update and the job
  /// generator treat it as started (State 300 and above).
  /// </summary>
  [TestClass]
  public class MaintenanceJobPauseTests
  {
    [TestMethod]
    public void test_PausedJob_IsPausedNotReady()
    {
      Guid JobId = Guid.NewGuid();
      Guid CollectionId = Guid.NewGuid();

      TEntityDataJM Job = TMaintenanceJobOperation.createPausedJob(JobId, CollectionId);

      Assert.AreEqual(JobId, Job.Id);
      Assert.AreEqual(CollectionId, Job.CollectionId);
      Assert.AreEqual(350, Job.Fields["State"]);
      Assert.AreEqual(2, Job.Fields["Action"]);
    }

    [TestMethod]
    public void test_PausedState_CountsAsStartedAndNotRunning()
    {
      int iState = (int)TMaintenanceJobOperation.createPausedJob(Guid.NewGuid(), Guid.NewGuid()).Fields["State"];

      Assert.IsTrue(iState >= 300, "a paused job counts as started");
      Assert.IsTrue(iState < 400, "a paused job is not running, so it can be started again");
    }
  }
}
