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
using HumanOS.Kernel.DataModel;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Maintenance.Agents.Tests
{
  /// <summary>
  /// Tests how the workplace agent counts the parts of a job from the part counter of the machine (CEG-18388). The
  /// script runs without a machine: a stub holds the port values and the measured cycle time is set by the test.
  /// </summary>
  [TestClass]
  public class PerformanceProcessorTests
  {
    /// <summary>
    /// Several parts between two samples all count, with the set time of all of them against the measured time
    /// </summary>
    [TestMethod]
    public void test_CounterStepOfSeveralParts_CountsAllParts()
    {
      processCount(200, fCycleMinutes: 240, fSetCycleTime: 0.6);

      Assert.AreEqual(210.0, m_Stub.getValue<double>("ProducedQuantity"));
      Assert.AreEqual(0.5, m_Stub.getValue<double>("MachinePerformance"), 1e-6);
    }

    /// <summary>
    /// A counter that starts again counts its new value; a restart at 0 adds no part
    /// </summary>
    [TestMethod]
    public void test_CounterReset_CountsNewValue()
    {
      processCount(5, fCycleMinutes: 1, fSetCycleTime: 1);
      m_Stub.setInput("CurrentQuantity", 15.0);

      processCount(0, fCycleMinutes: 1, fSetCycleTime: 1);
      Assert.AreEqual(15.0, m_Stub.getValue<double>("ProducedQuantity"));

      processCount(2, fCycleMinutes: 1, fSetCycleTime: 1);
      Assert.AreEqual(17.0, m_Stub.getValue<double>("ProducedQuantity"));
    }

    /// <summary>
    /// A disconnected machine reads as counter 0 with a bad state. That is no reset: after the reconnection only the
    /// parts made in the meantime count, not the whole counter.
    /// </summary>
    [TestMethod]
    public void test_Disconnection_CountsOnlyPartsMadeMeanwhile()
    {
      processCount(1, fCycleMinutes: 1, fSetCycleTime: 1);
      m_Stub.setInput("CurrentQuantity", 11.0);

      m_Stub.setInput("PartCounter", 0, EDataState.BadNotActive);
      m_Processor.process(m_Stub.Node);
      Assert.AreEqual(11.0, m_Stub.getValue<double>("ProducedQuantity"));

      processCount(6, fCycleMinutes: 5, fSetCycleTime: 1);
      Assert.AreEqual(16.0, m_Stub.getValue<double>("ProducedQuantity"));
    }

    /// <summary>
    /// An agent that starts before the machine is connected takes the first counter it gets as it is
    /// </summary>
    [TestMethod]
    public void test_FirstSampleBeforeConnection_CountsNothing()
    {
      TProcessingNodeStub Stub = TProcessingNodeStub.createStub();
      TTestProcessor Processor = new TTestProcessor() { CycleMinutes = 1 };
      Stub.setInput("JobState", 400);
      Stub.setInput("CurrentQuantity", 10.0);
      Stub.setInput("PartCounter", 0, EDataState.BadNotActive);
      Processor.process(Stub.Node);

      Stub.setInput("PartCounter", 1500);
      Processor.process(Stub.Node);
      Assert.IsFalse(Stub.Writes.Contains("ProducedQuantity"));

      Stub.setInput("PartCounter", 1501);
      Processor.process(Stub.Node);
      Assert.AreEqual(11.0, Stub.getValue<double>("ProducedQuantity"));
    }

    /// <summary>
    /// An agent that starts during production takes the counter as it is and books none of the parts made before
    /// </summary>
    [TestMethod]
    public void test_FirstSampleInProduction_CountsNothing()
    {
      TProcessingNodeStub Stub = TProcessingNodeStub.createStub();
      TTestProcessor Processor = new TTestProcessor() { CycleMinutes = 1 };
      Stub.setInput("MachineState", 200);
      Stub.setInput("JobState", 400);
      Stub.setInput("PartCounter", 1500);
      Stub.setInput("CurrentQuantity", 10.0);

      Processor.process(Stub.Node);

      Assert.IsFalse(Stub.Writes.Contains("ProducedQuantity"));
    }

    /// <summary>
    /// The last cycle time is the time of one part: the measured time is shared by all parts of a step, and a counter
    /// that restarts at 0 made no part and leaves it as it is
    /// </summary>
    [TestMethod]
    public void test_LastCycleTime_IsTheTimeOfOnePart()
    {
      processCount(4, fCycleMinutes: 6, fSetCycleTime: 1);
      Assert.AreEqual(1.5, m_Stub.getValue<double>("LastCycleTime"), 1e-6);

      processCount(0, fCycleMinutes: 9, fSetCycleTime: 1);
      Assert.AreEqual(1.5, m_Stub.getValue<double>("LastCycleTime"), 1e-6);
    }

    /// <summary>
    /// A machine that counts part by part counts one part per step
    /// </summary>
    [TestMethod]
    public void test_SinglePart_CountsOne()
    {
      processCount(1, fCycleMinutes: 2, fSetCycleTime: 1);

      Assert.AreEqual(11.0, m_Stub.getValue<double>("ProducedQuantity"));
      Assert.AreEqual(0.5, m_Stub.getValue<double>("MachinePerformance"), 1e-6);
    }

    /// <summary>
    /// Starts with a job in production on a running machine, counter at 0
    /// </summary>
    [TestInitialize]
    public void initialize()
    {
      m_Stub = TProcessingNodeStub.createStub();
      m_Processor = new TTestProcessor();
      m_Stub.setInput("MachineState", 200);
      m_Stub.setInput("JobState", 400);
      m_Stub.setInput("PartCounter", 0);
      m_Stub.setInput("CurrentQuantity", 10.0);
      m_Processor.process(m_Stub.Node);
    }

    private void processCount(int iPartCounter, double fCycleMinutes, double fSetCycleTime)
    {
      m_Processor.CycleMinutes = fCycleMinutes;
      m_Stub.setInput("PartCounter", iPartCounter);
      m_Stub.setInput("SetCycleTime", fSetCycleTime);
      m_Processor.process(m_Stub.Node);
    }

    private class TTestProcessor : TPerformanceProcessor
    {
      public double CycleMinutes { get; set; }

      protected override double getMeasuredCycleMinutes()
      {
        return CycleMinutes;
      }
    }

    private TTestProcessor m_Processor;
    private TProcessingNodeStub m_Stub;
  }
}
