/*****************************************************************************
 * Copyright (C) by CyberTech Engineering 2024 – www.cybertech.swiss         *
 *****************************************************************************
 * Project: HumanOS (R)
 * Date   : 2024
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
  /// Tests how the workplace agent adds the scrap counter of the machine to the bad quantity of a job (CEG-18388). The
  /// script runs without a machine: a stub holds the port values.
  /// </summary>
  [TestClass]
  public class ScrapProcessorTests
  {
    /// <summary>
    /// A counter that starts again counts its new value; a restart at 0 adds no scrap
    /// </summary>
    [TestMethod]
    public void test_CounterReset_CountsNewValue()
    {
      processCount(0);
      Assert.IsFalse(m_Stub.Writes.Contains("BadQuantity"));

      processCount(2);
      Assert.AreEqual(5.0, m_Stub.getValue<double>("BadQuantity"));
    }

    /// <summary>
    /// The steps of the counter add to the scrap the job already has, however many parts a step holds
    /// </summary>
    [TestMethod]
    public void test_CounterStep_AddsToBadQuantity()
    {
      processCount(24);

      Assert.AreEqual(7.0, m_Stub.getValue<double>("BadQuantity"));
    }

    /// <summary>
    /// A disconnected machine reads as counter 0 with a bad state. That is no reset: after the reconnection only the
    /// scrap made in the meantime counts.
    /// </summary>
    [TestMethod]
    public void test_Disconnection_CountsOnlyScrapMadeMeanwhile()
    {
      m_Stub.setInput("ScrapCounter", 0, EDataState.BadNotActive);
      m_Processor.process(m_Stub.Node);
      Assert.IsFalse(m_Stub.Writes.Contains("BadQuantity"));

      processCount(21);
      Assert.AreEqual(4.0, m_Stub.getValue<double>("BadQuantity"));
    }

    /// <summary>
    /// A machine without a scrap counter never changes the bad quantity
    /// </summary>
    [TestMethod]
    public void test_NoScrapCounter_WritesNothing()
    {
      TProcessingNodeStub Stub = TProcessingNodeStub.createStub();
      TScrapProcessor Processor = new TScrapProcessor();
      Stub.setInput("JobState", 400);
      Stub.setInput("CurrentBadQuantity", 3.0);

      Processor.process(Stub.Node);
      Processor.process(Stub.Node);

      Assert.IsFalse(Stub.Writes.Contains("BadQuantity"));
    }

    /// <summary>
    /// Scrap made outside the production of a job, e.g. in setup, belongs to no job and is not booked later either
    /// </summary>
    [TestMethod]
    public void test_ScrapOutsideProduction_IsNotBooked()
    {
      m_Stub.setInput("JobState", 300);
      processCount(23);
      Assert.IsFalse(m_Stub.Writes.Contains("BadQuantity"));

      m_Stub.setInput("JobState", 400);
      processCount(24);
      Assert.AreEqual(4.0, m_Stub.getValue<double>("BadQuantity"));
    }

    /// <summary>
    /// Starts each test with a job in production that has 3 bad parts, and the counter at 20
    /// </summary>
    [TestInitialize]
    public void initialize()
    {
      m_Stub = TProcessingNodeStub.createStub();
      m_Processor = new TScrapProcessor();
      m_Stub.setInput("JobState", 400);
      m_Stub.setInput("CurrentBadQuantity", 3.0);
      processCount(20);
    }

    /// <summary>
    /// Runs the script with a new value of the counter
    /// </summary>
    private void processCount(int iCounter)
    {
      m_Stub.setInput("ScrapCounter", iCounter);
      m_Processor.process(m_Stub.Node);
    }

    private TScrapProcessor m_Processor;
    private TProcessingNodeStub m_Stub;
  }
}
