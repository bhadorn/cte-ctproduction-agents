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

using CyberTech;
using HumanOS.Kernel.Processing;
using HumanOS.Kernel.DataModel.Entity;
using System;

namespace HumanOS.IoT.Designer.Library.Scripts
{
  /// <summary>
  /// This script handles the micro stops of a machine.
  /// When when, the micro stops are regarded as production time.
  /// The script passes a state on only once. The WorkplaceStateStreamLogger sends the last state again every 10 s
  /// (SamplingRate -10: on a change and as keep alive), so it stays valid on the platform, also while a stop is held back.
  /// </summary>
  public class TWorkplaceStateStreamFilter : TAbstractProcessingScriptObject
  {
    ///<see cref="TAbstractProcessingScriptObject"/>
    public override void process(IProcessingNode Processor)
    {
      DateTime CurrentTime = getCurrentTime();
      double fMaxChangeOverTime = Processor.getProperty<double>("MaxChangeOverTime");
      if (PendingStopState != null && (CurrentTime - PendingSince).TotalMinutes > fMaxChangeOverTime)
      {
        Logger.writeDebug($"Stop exceeds the expected changeover time of {fMaxChangeOverTime} min. Send stop.");
        Processor.setProperty<TGenericEntity>("OutputPort", PendingStopState);
        PendingStopState = null;
      }
    
      // The node is sampled on a timer, so the input is null until the first state arrives
      TGenericEntity Entity = Processor.getProperty<TGenericEntity>("WorkplaceStateStreamFilter_InputPort");
      if (Entity != null && Entity.getValue<Guid>("Id") != LastEntityId)
      {
        LastEntityId = Entity.getValue<Guid>("Id");
      
        bool bSendState = true;
        int iCurrentMachineState = Entity.getValue<int>("MachineState");
      
        // If max changeover time is set -> check the stops
        // else send the state immediately
        if (TFloat.isPositive(fMaxChangeOverTime))
        {
          //Current state is production
          if (iCurrentMachineState >= 200 && iCurrentMachineState <= 299)
          {
            // The pending stop is processed but its machine state is changed to "Production"
            // Reason is, that the WorkplaceState entity also contains part counter, last cycletime etc.
            // These data must be passed to the platform
            if (PendingStopState != null)
            {
              Logger.writeDebug($"Detected changeover. Stop ignored.");
              PendingStopState.setValue("MachineState", iCurrentMachineState);
              Processor.setProperty<TGenericEntity>("OutputPort", PendingStopState);
              PendingStopState = null;
            }
            LastProductionState = Entity;
          }
          else if (iCurrentMachineState >= 300 && iCurrentMachineState <= 399 && LastProductionState != null && PendingStopState == null)
          {
            PendingStopState = Entity;
            PendingSince = CurrentTime;
            bSendState = false; //wait until production has changed
            Logger.writeDebug($"Detected stop after production. Keep state in memory.");
          }
      
          //All other states reset the microstops
          else
          {
            //Pending stop state -> send it now
            if (PendingStopState != null)
            {
              Logger.writeDebug($"Ignore changeover due to other state '{iCurrentMachineState}'. Send stop.");
              Processor.setProperty<TGenericEntity>("OutputPort", PendingStopState);
              PendingStopState = null;
            }
            LastProductionState = null;
          }
        } //TFloat.isPositive(fMaxChangeOverTime)
      
        if (bSendState)
        {
          Logger.writeDebug($"Sending status '{iCurrentMachineState}'.");
          Processor.setProperty<TGenericEntity>("OutputPort", Entity);
        }
      } //Entity.Id != LastEntityId
    }
    
    /// <summary>
    /// Gets the current time (UTC). The tests replace it.
    /// </summary>
    protected virtual DateTime getCurrentTime()
    {
      return DateTime.UtcNow;
    }

    /// Id of the last entity sent
    private Guid LastEntityId { get; set; }
    
    /// Entity of the last production state
    private TGenericEntity LastProductionState { get; set; }
    
    /// Time the pending stop was held back
    private DateTime PendingSince { get; set; }

    /// Entity of the pending stop state
    private TGenericEntity PendingStopState { get; set; }
  }
}
