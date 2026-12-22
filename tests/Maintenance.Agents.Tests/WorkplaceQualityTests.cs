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
using HumanOS.Kernel;
using HumanOS.PeMiL.PlatformBinding.Pipelines;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace Maintenance.Agents.Tests
{
  /// <summary>
  /// Tests the script of Pipeline.Workplace.Quality (CEG-18388). The tests run headless: no runtime or machine is
  /// involved, the workplace is a stub, and the result is the value the script passes to the node QualityStop.
  /// </summary>
  [TestClass]
  public class WorkplaceQualityTests
  {
    /// <summary>
    /// Domain rule: a workplace is also found by its property WorkplaceId, because a device can have an id of its own.
    /// The assertion proves the stop reaches such a workplace.
    /// </summary>
    [TestMethod]
    public async Task test_DeviceWithWorkplaceProperty_IsFoundAsync()
    {
      Guid WorkplaceId = Guid.NewGuid();
      m_Device.Properties["WorkplaceId"] = WorkplaceId;

      await runAsync("qualityHold", $"{{ \"WorkplaceId\": \"{WorkplaceId}\" }}").ConfigureAwait(false);

      CollectionAssert.AreEqual(new object[] { true }, m_QualityStop.PassedValues);
    }

    /// <summary>
    /// Domain rule: qualityHold stops the workplace for quality reasons. The assertion proves QualityStop is set once.
    /// </summary>
    [TestMethod]
    public async Task test_Hold_SetsQualityStopAsync()
    {
      await runAsync("qualityHold", getArguments()).ConfigureAwait(false);

      CollectionAssert.AreEqual(new object[] { true }, m_QualityStop.PassedValues);
    }

    /// <summary>
    /// Domain rule: a call without a workplace must not hit any workplace. The assertions prove it fails and writes
    /// nothing, with empty arguments as well as with none.
    /// </summary>
    [TestMethod]
    [DataRow("{}")]
    [DataRow("{ \"WorkplaceId\": null }")]
    [DataRow(null)]
    public async Task test_MissingWorkplaceId_IsRefusedAsync(string nstrArguments)
    {
      await Assert.ThrowsExactlyAsync<ArgumentException>(() => runAsync("qualityHold", nstrArguments)).ConfigureAwait(false);

      Assert.IsEmpty(m_QualityStop.PassedValues);
    }

    /// <summary>
    /// Domain rule: a workplace with a device template older than 2.4 has no QualityStop. The assertion proves the user
    /// gets an error that names the workplace instead of a stop that never happens.
    /// </summary>
    [TestMethod]
    public async Task test_OldDeviceTemplate_NamesTheWorkplaceAsync()
    {
      m_Device = TNodeStub.createGroup("Lathe 7", TNodeStub.createGroup("MachineState"));

      ArgumentException Exc = await Assert.ThrowsExactlyAsync<ArgumentException>(() => runAsync("qualityHold", getArguments())).ConfigureAwait(false);

      StringAssert.Contains(Exc.Message, "Lathe 7");
    }

    /// <summary>
    /// Domain rule: qualityRelease lets the workplace go on. The assertion proves QualityStop is reset once.
    /// </summary>
    [TestMethod]
    public async Task test_Release_ResetsQualityStopAsync()
    {
      await runAsync("qualityRelease", getArguments()).ConfigureAwait(false);

      CollectionAssert.AreEqual(new object[] { false }, m_QualityStop.PassedValues);
    }

    /// <summary>
    /// Domain rule: only the two quality actions change the stop. The assertions prove any other trigger fails and
    /// writes nothing.
    /// </summary>
    [TestMethod]
    public async Task test_UnknownAction_IsRefusedAsync()
    {
      await Assert.ThrowsExactlyAsync<ArgumentException>(() => runAsync("start", getArguments())).ConfigureAwait(false);

      Assert.IsEmpty(m_QualityStop.PassedValues);
    }

    [TestInitialize]
    public void initialize()
    {
      m_QualityStop = TNodeStub.createDataNode<bool>("QualityStop");
      m_Device = TNodeStub.createGroup("Workplace", TNodeStub.createGroup("MachineState", m_QualityStop));
    }

    //Gets the arguments the platform sends for the workplace
    private string getArguments()
    {
      return $"{{ \"WorkplaceId\": \"{m_Device.GlobalId}\" }}";
    }

    //Runs the script like the pipeline does
    private async Task runAsync(string strAction, string nstrArguments)
    {
      TTestOperation Operation = new TTestOperation() { Logger = TLoggerStub.createLogger() };
      await Operation.runTestAsync(TNodeStub.createKernel(m_Device), new TPipelineExecutionContext()
      {
        TriggerAction = strAction,
        TriggerActionArguments = nstrArguments
      }).ConfigureAwait(false);
    }

    /// <summary>
    /// Opens the job of the script for the tests
    /// </summary>
    private class TTestOperation : TWorkplaceQualityOperation
    {
      public async Task runTestAsync(IKernelAccess Kernel, TPipelineExecutionContext Context)
      {
        await runJobAsync(Kernel, null, Context, CancellationToken.None).ConfigureAwait(false);
      }
    }

    private TNodeStub m_Device;
    private TNodeStub m_QualityStop;
  }
}
