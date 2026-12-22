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
using HumanOS.Kernel.DataModel;
using HumanOS.Kernel.Processing;
using System.Diagnostics;

namespace HumanOS.IoT.Designer.Library.Scripts
{
  /// <summary>
  /// Script to measure the job performance
  /// </summary>
  public class TPerformanceProcessor : TAbstractProcessingScriptObject
  {
    #region Constants

    private const int JobState_Production = 400;
    private const int JobState_ProductionMax = 499;

    #endregion Constants

    ///<see cref="TAbstractProcessingScriptObject"/>
    public override void process(IProcessingNode Processor)
    {
      if (m_bFirstRun)
      {
        m_bFirstRun = false;
        m_CycleTimeWatch.Stop();
        m_CycleTimeWatch.Reset();
        Processor.setProperty<double>("LastCycleTime", 0);
        Processor.setProperty<double>("MachinePerformance", 1);
      }
    
      int iMachineState = Processor.getProperty<int>("MachineState");
      int iJobState = Processor.getProperty<int>("JobState");
      int iPartCounter = Processor.getProperty<int>("PartCounter");
      double fSetCycleTime = Processor.getProperty<double>("SetCycleTime");

      //A disconnected machine reads as counter 0 with a bad state, which is no reset: only good readings count
      bool bCounterGood = Processor.queryPort(EPortDirection.Input, n => n.Name == "PartCounter")?.DataState == EDataState.Good;

      //The first reading is the baseline: parts counted before the agent started are not booked again. A value kept from
      // the last run also serves, so the parts made while the agent was not running count.
      if (!m_bHasBaseline &&
          (bCounterGood || iPartCounter > 0))
      {
        m_bHasBaseline = true;
        m_iLastPartCounter = iPartCounter;
      }

      if (iJobState >= JobState_Production && iJobState <= JobState_ProductionMax)
      {
        //New parts -> reset the cycle time. Several parts can be made between two samples; a counter that starts again
        // counts its new value.
        if (bCounterGood &&
            iPartCounter != m_iLastPartCounter)
        {
          double fCurrentQuantity = Processor.getProperty<double>("CurrentQuantity");
          int iParts = iPartCounter > m_iLastPartCounter ?
                       iPartCounter - m_iLastPartCounter :
                       iPartCounter;
          m_CycleTimeWatch.Stop();
          
          double fCycleTime = getMeasuredCycleMinutes();
          double fMachinePerformance = 1;
          if (TFloat.isNonZero(fSetCycleTime) && TFloat.isNonZero(fCycleTime))
          {
            fMachinePerformance = fSetCycleTime * iParts / fCycleTime;
            if (fMachinePerformance > 1)
            {
              fMachinePerformance = 1;
            }
          }
          m_CycleTimeWatch.Reset();
          m_iLastPartCounter = iPartCounter;
          if (iParts > 0)
          {
            Processor.setProperty<double>("LastCycleTime", fCycleTime / iParts);
            Processor.setProperty<double>("ProducedQuantity", fCurrentQuantity + iParts);
            Processor.setProperty<double>("MachinePerformance", fMachinePerformance);
          }
        }
      
        //Machine is in production and has a job assigned
        else if (iMachineState >= 200 && iMachineState <= 299)
        {
          if (!m_CycleTimeWatch.IsRunning)
          {
            m_CycleTimeWatch.Start();
          }
        }
        else
        {
          m_CycleTimeWatch.Stop();
        }
      } //iJobState == JobState_Production
      else
      {
        m_CycleTimeWatch.Stop();
        if (bCounterGood)
        {
          m_iLastPartCounter = iPartCounter;
        }
      } //iJobState != JobState_Production

      Processor.setProperty<double>("CurrentCycleTime", m_CycleTimeWatch.ElapsedMilliseconds / 60000.0);
    }
    
    /// <summary>
    /// Gets the time since the last count while the machine produced, in minutes. The tests replace it.
    /// </summary>
    protected virtual double getMeasuredCycleMinutes()
    {
      return m_CycleTimeWatch.ElapsedMilliseconds / 60000.0;
    }

    private bool m_bFirstRun = true;
    private bool m_bHasBaseline = false;
    private Stopwatch m_CycleTimeWatch = new Stopwatch();
    private int m_iLastPartCounter = 0;
  }
}
