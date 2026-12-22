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

using HumanOS.Kernel.DataModel;
using HumanOS.Kernel.Processing;

namespace HumanOS.IoT.Designer.Library.Scripts
{
  /// <summary>
  /// Adds the bad parts the machine counts to the bad quantity of the job. A machine without the signal ScrapCounter
  /// leaves the port without a good value; the bad quantity then stays as it is.
  /// </summary>
  public class TScrapProcessor : TAbstractProcessingScriptObject
  {
    #region Constants

    private const int JobState_Production = 400;
    private const int JobState_ProductionMax = 499;

    #endregion Constants

    ///<see cref="TAbstractProcessingScriptObject"/>
    public override void process(IProcessingNode Processor)
    {
      int iJobState = Processor.getProperty<int>("JobState");
      int iScrapCounter = Processor.getProperty<int>("ScrapCounter");

      //A disconnected machine reads as counter 0 with a bad state, which is no reset: only good readings count
      bool bCounterGood = Processor.queryPort(EPortDirection.Input, n => n.Name == "ScrapCounter")?.DataState == EDataState.Good;

      //The first reading is the baseline, as in PerformanceProcessor.cs: scrap counted before the agent started is not
      // booked again, a value kept from the last run also serves
      if (!m_bHasBaseline)
      {
        m_bHasBaseline = bCounterGood || iScrapCounter > 0;
        m_iLastScrapCounter = iScrapCounter;
      }
      else if (bCounterGood &&
               iScrapCounter != m_iLastScrapCounter)
      {
        //A counter that starts again counts its new value
        int iStep = iScrapCounter > m_iLastScrapCounter ?
                    iScrapCounter - m_iLastScrapCounter :
                    iScrapCounter;
        m_iLastScrapCounter = iScrapCounter;

        if (iStep > 0 &&
            iJobState >= JobState_Production &&
            iJobState <= JobState_ProductionMax)
        {
          Processor.setProperty<double>("BadQuantity", Processor.getProperty<double>("CurrentBadQuantity") + iStep);
        }
      }
    }

    private bool m_bHasBaseline = false;
    private int m_iLastScrapCounter = 0;
  }
}
