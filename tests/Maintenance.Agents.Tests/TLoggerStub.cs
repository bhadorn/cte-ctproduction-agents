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

using CyberTech.Diagnostics;
using System.Reflection;

namespace Maintenance.Agents.Tests
{
  /// <summary>
  /// Logger that drops every message
  /// </summary>
  public class TLoggerStub : DispatchProxy
  {
    /// <summary>
    /// Creates the logger
    /// </summary>
    public static ILogger createLogger()
    {
      return Create<ILogger, TLoggerStub>();
    }

    ///<see cref="DispatchProxy"/>
    protected override object Invoke(MethodInfo Method, object[] aArguments)
    {
      return null;
    }
  }
}
