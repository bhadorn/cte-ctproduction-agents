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

using HumanOS.Kernel;
using HumanOS.Kernel.DataModel;
using HumanOS.Kernel.Utils;
using HumanOS.Kernel.Workflow.Activity;
using HumanOS.PeMiL.PlatformBinding.JsonModels;
using HumanOS.PeMiL.PlatformBinding.Pipelines;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace HumanOS.IoT.Designer.Library.Scripts
{
  /// <summary>
  /// Pipeline script that sets and releases the quality stop of a workplace. The node MachineState/QualityStop turns the
  /// machine state into "Stopped: Quality" (340). It stops no machine by itself: a project links the node to a signal of
  /// the control if the machine has to stand still.
  /// </summary>
  public class TWorkplaceQualityOperation : TAbstractPipelineOperationScriptObject
  {
    ///<see cref="TAbstractPipelineOperationScriptObject"/>
    protected override async Task<TPipelineOutputJM> runJobAsync(IKernelAccess Kernel,
                                                                 IActivity Activity,
                                                                 TPipelineExecutionContext PipelineContext,
                                                                 CancellationToken Token)
    {
      try
      {
        Dictionary<string, object> ndicArguments = JsonConvert.DeserializeObject<Dictionary<string, object>>(PipelineContext.TriggerActionArguments ?? "{}");
        if (ndicArguments == null ||
            !ndicArguments.TryGetValue("WorkplaceId", out object nWorkplaceId) ||
            nWorkplaceId == null)
        {
          throw new ArgumentException("Argument 'WorkplaceId' is missing.");
        }
        Guid WorkplaceId = Guid.Parse(nWorkplaceId.ToString());

        IGroupRelation Device = await getDeviceAsync(Kernel, n => n.GlobalId == WorkplaceId || n.hasProperty("WorkplaceId", WorkplaceId), Token).ConfigureAwait(false);
        IGroupRelation nMachineStateGroup = Device.queryNode(n => n.Name == "MachineState") as IGroupRelation;
        IDataNode<bool> nQualityStop = nMachineStateGroup?.queryNode(n => n.Name == "QualityStop") as IDataNode<bool>;
        if (nQualityStop == null)
        {
          throw new ArgumentException($"Data node 'MachineState/QualityStop' of workplace '{Device.Name}' not found. Update its device template.");
        }

        switch (PipelineContext.TriggerAction)
        {
          case "qualityHold":
            nQualityStop.passValue(true);
            writeInfo($"Quality stop of workplace '{Device.Name}' set.");
            break;

          case "qualityRelease":
            nQualityStop.passValue(false);
            writeInfo($"Quality stop of workplace '{Device.Name}' released.");
            break;

          default:
            throw new ArgumentException($"Invalid trigger action '{PipelineContext.TriggerAction}'.");
        }
      }
      catch (Exception Exc) when (Exc.isNotCancelException())
      {
        writeError($"{Exc.Message}\n{Exc.StackTrace}");
        throw;
      }
      return new TPipelineOutputJM();
    }
  }
}
