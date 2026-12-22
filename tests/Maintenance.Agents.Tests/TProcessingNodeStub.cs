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
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace Maintenance.Agents.Tests
{
  /// <summary>
  /// Processing node that keeps the port values in memory. A port without a value reads as default(T). Only the generic
  /// getProperty and setProperty and the state of an input port (queryPort) are supported, which is all the processors
  /// under test use.
  /// </summary>
  public class TProcessingNodeStub : DispatchProxy
  {
    /// <summary>
    /// Creates a node with its stub
    /// </summary>
    public static TProcessingNodeStub createStub()
    {
      IProcessingNode Node = Create<IProcessingNode, TProcessingNodeStub>();
      TProcessingNodeStub Stub = (TProcessingNodeStub)(object)Node;
      Stub.Node = Node;
      return Stub;
    }

    /// <summary>
    /// Gets the value of a port
    /// </summary>
    public T getValue<T>(string strName)
    {
      return m_dicValues.TryGetValue(strName, out object nValue) ? (T)nValue : default;
    }

    /// <summary>
    /// Sets an input value without recording it as a write of the script
    /// </summary>
    public void setInput(string strName, object Value, EDataState eState = EDataState.Good)
    {
      m_dicValues[strName] = Value;
      m_dicStates[strName] = eState;
    }

    /// <summary>
    /// Node to pass to the script
    /// </summary>
    public IProcessingNode Node { get; private set; }

    /// <summary>
    /// Names of the ports the script wrote, in order
    /// </summary>
    public List<string> Writes { get; } = new List<string>();

    ///<see cref="DispatchProxy"/>
    protected override object Invoke(MethodInfo Method, object[] aArguments)
    {
      object nResult = null;
      string strName = aArguments.Length > 0 ? aArguments[0] as string : null;
      if (Method.Name == "getProperty" && strName != null)
      {
        if (!m_dicValues.TryGetValue(strName, out nResult) && Method.ReturnType.IsValueType)
        {
          nResult = Activator.CreateInstance(Method.ReturnType);
        }
      }
      else if (Method.Name == "setProperty" && strName != null)
      {
        m_dicValues[strName] = aArguments[1];
        Writes.Add(strName);
      }
      else if (Method.Name == "queryPort")
      {
        Func<IPort, bool> dQuery = (Func<IPort, bool>)aArguments[1];
        nResult = m_dicStates.Select(n => TPortStub.createPort(n.Key, n.Value)).FirstOrDefault(dQuery);
      }
      else
      {
        throw new NotSupportedException($"The stub does not support '{Method.Name}'.");
      }
      return nResult;
    }

    private readonly Dictionary<string, EDataState> m_dicStates = new Dictionary<string, EDataState>();
    private readonly Dictionary<string, object> m_dicValues = new Dictionary<string, object>();
  }
}
