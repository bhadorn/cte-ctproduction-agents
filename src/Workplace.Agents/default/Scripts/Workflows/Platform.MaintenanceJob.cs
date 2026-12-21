/*****************************************************************************
 * Copyright (C) by CyberTech Engineering 2025 – www.cybertech.swiss         *
 *****************************************************************************
 * Project: HumanOS (R)
 * Date   : 2025
 *****************************************************************************
 * License:                                                                  *
 *   This library is protected software; you are not allowed to redistribute *
 *   whole or part of it to other companies or external persons without the  *
 *   authorization of the CEO CyberTech Engineering GmbH.                    *
 *****************************************************************************/

using HumanOS.Kernel;
using HumanOS.Kernel.DataModel;
using HumanOS.Kernel.Processing;
using HumanOS.Kernel.Utils;
using HumanOS.Kernel.Workflow.Activity;
using HumanOS.PeMiL.PlatformBinding.JsonModels;
using HumanOS.PeMiL.PlatformBinding.Pipelines;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace HumanOS.IoT.Designer.Library.Scripts
{
  /// <summary>
  /// Example of a workflow operation script
  /// </summary>
  public class TMaintenanceJobOperation : TAbstractPipelineOperationScriptObject
  {
  
    //A paused job was started (300 and above), so the Excel sync, the timeline update and the job generator leave it
    //alone, and is not running (below 400), so it can be started again (CEG-18851).
    private const int JobState_Paused = 350;
    private const int JobState_Running = 400;
    private const int JobState_Done = 900;
    
    private const int JobAction_Started = 1;
    private const int JobAction_Paused = 2;
    private const int JobAction_Done = 3;
    
    ///<see cref="TAbstractPipelineOperationScriptObject"/>
    protected override async Task<TPipelineOutputJM> runJobAsync(IKernelAccess Kernel,
                                                                 IActivity Activity,
                                                                 TPipelineExecutionContext PipelineContext,
                                                                 CancellationToken Token)
    {
      TPipelineOutputJM Retval = new TPipelineOutputJM();

      try
      {
        Dictionary<string, object> dicArguments = JsonConvert.DeserializeObject<Dictionary<string, object>>(PipelineContext.TriggerActionArguments);

        if (!dicArguments.TryGetValue("WorkplaceId", out object WorkplaceIdObject))
        {
          throw new ArgumentException("Missing argument 'WorkplaceId'.");
        }
        Guid WorkplaceId = Guid.Parse(WorkplaceIdObject.ToString());
        
        IGroupRelation Device = await getDeviceAsync(Kernel, n => n.GlobalId == WorkplaceId || n.hasProperty("WorkplaceId", WorkplaceId), Token).ConfigureAwait(false);
        writeInfo($"Device found '{Device.Name}' ({Device.GlobalId})");
        
        List<TEntityDataJM> lstJobData = JsonConvert.DeserializeObject<List<TEntityDataJM>>(PipelineContext.DataInput) ?? new List<TEntityDataJM>();

        switch (PipelineContext.TriggerAction)
        {
          case "initialize":
            initialize(Device, lstJobData.FirstOrDefault());
            break;

          case "start":
            Retval.Data.AddRange(await startAsync(WorkplaceId, Device, lstJobData.First(), Token).ConfigureAwait(false));
            break;

          case "stop":
            Retval.Data.Add(await stopAsync(Device, lstJobData.First(), false, Token).ConfigureAwait(false));
            break;

          case "pause":
            Retval.Data.Add(await stopAsync(Device, lstJobData.First(), true, Token).ConfigureAwait(false));
            break;

          default:
            throw new ArgumentException($"Invalid trigger action '{PipelineContext.TriggerAction}'.");
        }
      }
      catch(Exception Exc) when (Exc.isNotCancelException())
      {
        writeError($"{Exc.Message}\n{Exc.StackTrace}");
        throw;
      }
      return await Task.FromResult(Retval);
    }

    /// <summary>
    /// Creates the data a pause writes back: the job becomes Paused, not Ready, so the portal does not show it as never
    /// started. Public for the tests of Maintenance.Agents.Tests.
    /// </summary>
    /// <param name="JobId">the paused job</param>
    /// <param name="CollectionId">the collection of the maintenance jobs</param>
    /// <returns>the fields of the paused job</returns>
    public static TEntityDataJM createPausedJob(Guid JobId, Guid CollectionId)
    {
      TEntityDataJM Retval = new TEntityDataJM()
      {
        Id = JobId,
        CollectionId = CollectionId
      };
      Retval.Fields["State"] = JobState_Paused;
      Retval.Fields["Action"] = JobAction_Paused;
      return Retval;
    }

    /// <summary>
    /// Gets the actual start of a job the agent starts: the RunningSince the start action wrote just before the
    /// pipeline, while the job has not counted any time yet (Duration zero); a later start keeps the first one. The
    /// input of a pipeline template without Duration or RunningSince (before CEG-19248 the action wrote StartDate
    /// itself) gives none. Public for the tests of Maintenance.Agents.Tests.
    /// </summary>
    /// <param name="JobData">the job as the data input of the pipeline gives it</param>
    /// <param name="oStartDate">the actual start (UTC), default when there is none</param>
    /// <returns>true when the start sets the actual start of the job</returns>
    public static bool tryGetStartDate(TEntityDataJM JobData, out DateTime oStartDate)
    {
      oStartDate = default(DateTime);
      bool bRetval = false;
      if (tryReadTimeSpan(JobData, "Duration", out TimeSpan Duration) &&
          Duration == TimeSpan.Zero &&
          tryReadUtcDateTime(JobData, "RunningSince", out DateTime RunningSince) &&
          RunningSince.Year > 1)
      {
        oStartDate = RunningSince;
        bRetval = true;
      }
      return bRetval;
    }
    
    //Starts the job on the device
    private async Task<IEnumerable<TEntityDataJM>> startAsync(Guid WorkplaceId, IGroupRelation Device, TEntityDataJM JobData, CancellationToken Token)
    {
      List<TEntityDataJM> lstRetval = new List<TEntityDataJM>();
      TEntityDataJM JobToStart = new TEntityDataJM()
      {
        Id = JobData.Id,
        CollectionId = JobData.CollectionId
      };
      JobToStart.Fields["State"] = JobState_Running;
      JobToStart.Fields["Action"] = JobAction_Started;
      
      //Explicitly set the workplace
      JobToStart.Fields["WorkplaceId"] = WorkplaceId;
      
      //The actual start is set only here, once the start is confirmed, so a start whose pipeline fails changes nothing
      if (tryGetStartDate(JobData, out DateTime StartDate))
      {
        JobToStart.Fields["StartDate"] = StartDate;
      }
      else if (tryReadTimeSpan(JobData, "Duration", out TimeSpan Duration) &&
               Duration == TimeSpan.Zero)
      {
        Logger.writeWarning($"Maintenance job '{JobData.Id}': RunningSince '{JobData.readFieldStringValue("RunningSince", "")}' of the data input cannot be read, StartDate is not set.");
      }

      Guid MaintenanceJobId = JobData.Id;
      
      (IDataNode<Guid> MaintenanceJob,
       IDataNode<int> MaintenanceState) = getMachineStateNodesGroup(Device);
      
      //Pause the previous job before starting the new job
      // All data are written back to this job
      if (MaintenanceJob.Value != Guid.Empty)
      {
        //Stops the job on the workplace
        MaintenanceState.passValue(0);
        lstRetval.Add(createPausedJob(MaintenanceJob.Value, JobData.CollectionId));
        writeInfo($"Maintenance job '{MaintenanceJob.Value}' paused.");
      }
      
      //Write the new job data
      MaintenanceJob.passValue(MaintenanceJobId);
      
      //Starts the job on the workplace
      MaintenanceState.passValue(1); 
      
      writeInfo($"Maintenance job '{JobData.readField<string>("Name", "")}' started.");
      
      lstRetval.Add(JobToStart);
      return await Task.FromResult(lstRetval).ConfigureAwait(false);
    }
    
    //Stops the job
    private async Task<TEntityDataJM> stopAsync(IGroupRelation Device, TEntityDataJM JobData, bool bPauseOnly, CancellationToken Token)
    {
      //A stop writes the same fields as a pause, only Done instead of Paused
      TEntityDataJM Retval = createPausedJob(JobData.Id, JobData.CollectionId);
      if (!bPauseOnly)
      {
        Retval.Fields["State"] = JobState_Done;
        Retval.Fields["Action"] = JobAction_Done;
      }

       (IDataNode<Guid> MaintenanceJob,
       IDataNode<int> MaintenanceState) = getMachineStateNodesGroup(Device);

      //A late or repeated stop of a job that no longer holds the workplace must leave the job that
      // holds it now untouched: only the platform side of the stopped job changes. An agent that lost
      // its memory holds no job, so the stop still clears the state.
      if (MaintenanceJob.Value != Guid.Empty &&
          MaintenanceJob.Value != JobData.Id)
      {
        Logger.writeWarning($"Maintenance job '{JobData.Id}' does not hold the workplace; job '{MaintenanceJob.Value}' does and is kept.");
      }
      else
      {
        //Stops the job on the workplace
        MaintenanceState.passValue(0);

        //Clear the memory
        MaintenanceJob.passValue(Guid.Empty);
      }

      if (bPauseOnly)
      {
        writeInfo($"Maintenance job '{JobData.readField<string>("Name", "")}' paused.");
      }
      else
      {
        writeInfo($"Maintenance job '{JobData.readField<string>("Name", "")}' stopped.");
      }
      return await Task.FromResult(Retval).ConfigureAwait(false);
    }

    //Restores the maintenance data nodes after an agent restart. A workplace that still holds a
    // maintenance job keeps it. Writes nothing back.
    private void initialize(IGroupRelation Device, TEntityDataJM nJobData)
    {
      (IDataNode<Guid> MaintenanceJob,
       IDataNode<int> MaintenanceState) = getMachineStateNodesGroup(Device);

      if (MaintenanceJob.Value != Guid.Empty)
      {
        writeInfo($"Maintenance job '{MaintenanceJob.Value}' still present. Initialization skipped.");
        return;
      }
      if (nJobData == null)
      {
        writeInfo("No running maintenance job. Nothing to initialize.");
        return;
      }

      MaintenanceJob.passValue(nJobData.Id);
      MaintenanceState.passValue(1);
      writeInfo($"Maintenance job '{nJobData.Id}' initialized.");
    }

    //Reads a duration, rendered by the data input as text (e.g. 00:00:00). A field without value counts as zero, like
    // the default of the platform; a missing field gives none.
    private static bool tryReadTimeSpan(TEntityDataJM JobData, string strName, out TimeSpan oValue)
    {
      oValue = TimeSpan.Zero;
      bool bRetval = false;
      if (JobData.Fields.TryGetValue(strName, out object nValue))
      {
        object nPlain = nValue is JValue jValue ? jValue.Value : nValue;
        string strValue = Convert.ToString(nPlain, CultureInfo.InvariantCulture);
        if (string.IsNullOrWhiteSpace(strValue))
        {
          bRetval = true;
        }
        else if (TimeSpan.TryParse(strValue, CultureInfo.InvariantCulture, out TimeSpan Parsed))
        {
          oValue = Parsed;
          bRetval = true;
        }
      }
      return bRetval;
    }

    //Reads a time stamp of the platform as UTC. The data input renders it without offset (the platform stores UTC);
    // the JSON reader turns it into a DateTime (of local kind for a text with offset) or leaves it a string.
    private static bool tryReadUtcDateTime(TEntityDataJM JobData, string strName, out DateTime oValue)
    {
      oValue = default(DateTime);
      bool bRetval = false;
      if (JobData.Fields.TryGetValue(strName, out object nValue) &&
          nValue != null)
      {
        object Value = nValue is JValue jValue ? jValue.Value : nValue;
        if (Value is DateTime Stamp)
        {
          oValue = Stamp.Kind == DateTimeKind.Local ? Stamp.ToUniversalTime() : DateTime.SpecifyKind(Stamp, DateTimeKind.Utc);
          bRetval = true;
        }
        else if (Value is string strValue &&
                 DateTime.TryParse(strValue, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out DateTime Parsed))
        {
          oValue = Parsed;
          bRetval = true;
        }
      }
      return bRetval;
    }

    //Gets the machine state relation
    private static (IDataNode<Guid> ProductionJob, 
                    IDataNode<int> MaintenanceState) getMachineStateNodesGroup(IGroupRelation Device)
    {
      IGroupRelation nMachineStateGroup = (IGroupRelation)Device.queryNode(n => n.Name == "MachineState");
      if (nMachineStateGroup == null)
      {
        throw new ArgumentException($"MachineState group not found.");
      }
      
      return ((IDataNode<Guid>)nMachineStateGroup.queryNode(n => n.Name == "MaintenanceJob"), 
              (IDataNode<int>)nMachineStateGroup.queryNode(n => n.Name == "MaintenanceState"));
    }
  }
}
