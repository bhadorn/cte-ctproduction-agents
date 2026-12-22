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

using HumanOS.Kernel.DataModel;
using HumanOS.Kernel.DataModel.Communication;
using HumanOS.Kernel.Processing;
using System;
using System.Reflection;

namespace Maintenance.Agents.Tests
{
  /// <summary>
  /// Port of a processing node with a name and a data state
  /// </summary>
  public class TPortStub : DispatchProxy
  {
    /// <summary>
    /// Creates a port
    /// </summary>
    public static IPort createPort(string strName, EDataState eState)
    {
      IPort Port = Create<IPort, TPortStub>();
      TPortStub Stub = (TPortStub)(object)Port;
      Stub.m_strName = strName;
      Stub.m_eState = eState;
      return Port;
    }

    ///<see cref="DispatchProxy"/>
    protected override object Invoke(MethodInfo Method, object[] aArguments)
    {
      return Method.Name switch
      {
        "get_Name" => m_strName,
        "get_DataState" => m_eState,
        _ => throw new NotSupportedException($"The stub does not support '{Method.Name}'.")
      };
    }

    private EDataState m_eState;
    private string m_strName;
  }
}
