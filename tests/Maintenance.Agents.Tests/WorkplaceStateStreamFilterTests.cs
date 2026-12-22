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
using HumanOS.Kernel.DataModel.Entity;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Maintenance.Agents.Tests
{
  /// <summary>
  /// Tests when the workplace agent passes a stop on that may be a micro stop (CEG-18388). The script runs without a
  /// device: a stub holds the port values and the test sets the time.
  /// </summary>
  [TestClass]
  public class WorkplaceStateStreamFilterTests
  {
    /// <summary>
    /// A stop is held back for the changeover time and passed on once when that time is over
    /// </summary>
    [TestMethod]
    public void test_HeldStop_IsSentOnceAfterChangeOverTime()
    {
      TGenericEntity Stop = createState(300);
      runCycle(0, createState(200), fMaxChangeOverTime: 1);
      runCycle(1, Stop, fMaxChangeOverTime: 1);
      runCycle(30, fMaxChangeOverTime: 1);
      Assert.AreEqual(1, m_lstSent.Count);

      runCycle(31, fMaxChangeOverTime: 1);
      Assert.AreSame(Stop, m_lstSent.Last());

      runCycle(60, fMaxChangeOverTime: 1);
      Assert.AreEqual(2, m_lstSent.Count);
    }

    /// <summary>
    /// Without a state of the machine there is nothing to pass on
    /// </summary>
    [TestMethod]
    public void test_NoState_SendsNothing()
    {
      runCycle(0);
      runCycle(60);

      Assert.AreEqual(0, m_lstSent.Count);
    }

    private TGenericEntity createState(int iMachineState)
    {
      TGenericEntity Result = new TGenericEntity(new List<TEntityField>()
      {
        new TEntityField("Id", typeof(Guid), true, false),
        new TEntityField("MachineState", typeof(int), false, false, 0, 0, 0, false, false),
        new TEntityField("TimeStamp", typeof(DateTime), false, false, DateTime.MinValue, 0, 0, false, false)
      });
      Result.setValue("MachineState", iMachineState);
      Result.setValue("TimeStamp", m_StateTime);
      return Result;
    }

    //Runs one cycle after the given seconds and collects what the filter sent
    private void runCycle(double fSeconds, TGenericEntity nState = null, double fMaxChangeOverTime = 0)
    {
      m_Filter.Now = m_Filter.Now.AddSeconds(fSeconds);
      if (nState != null)
      {
        m_Stub.setInput("WorkplaceStateStreamFilter_InputPort", nState);
      }
      m_Stub.setInput("MaxChangeOverTime", fMaxChangeOverTime);
      m_Stub.Writes.Clear();
      m_Filter.process(m_Stub.Node);
      if (m_Stub.Writes.Contains("OutputPort"))
      {
        m_lstSent.Add(m_Stub.getValue<TGenericEntity>("OutputPort"));
      }
    }

    private class TTestFilter : TWorkplaceStateStreamFilter
    {
      public DateTime Now { get; set; } = new DateTime(2026, 12, 22, 12, 0, 0, DateTimeKind.Utc);

      protected override DateTime getCurrentTime()
      {
        return Now;
      }
    }

    private readonly TTestFilter m_Filter = new TTestFilter() { Logger = TLoggerStub.createLogger() };
    private readonly List<TGenericEntity> m_lstSent = new List<TGenericEntity>();
    private readonly DateTime m_StateTime = new DateTime(2026, 12, 22, 11, 0, 0, DateTimeKind.Utc);
    private readonly TProcessingNodeStub m_Stub = TProcessingNodeStub.createStub();
  }
}
