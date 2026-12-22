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

using HumanOS.Kernel;
using HumanOS.Kernel.DataModel;
using HumanOS.Kernel.DataModel.Space;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Threading.Tasks;

namespace Maintenance.Agents.Tests
{
  /// <summary>
  /// Node, node space and kernel in one stub: it has a name, an id, properties and child nodes, and records the values
  /// passed to it. Only what the pipeline scripts under test use is supported.
  /// </summary>
  public class TNodeStub : DispatchProxy
  {
    /// <summary>
    /// Creates a data node
    /// </summary>
    public static TNodeStub createDataNode<T>(string strName)
    {
      return createStub<IDataNode<T>>(strName);
    }

    /// <summary>
    /// Creates a group with its child nodes
    /// </summary>
    public static TNodeStub createGroup(string strName, params TNodeStub[] aChildren)
    {
      return createStub<IGroupRelation>(strName, aChildren);
    }

    /// <summary>
    /// Creates a kernel whose node space holds the given devices
    /// </summary>
    public static IKernelAccess createKernel(params TNodeStub[] aDevices)
    {
      TNodeStub NodeSpace = createStub<INodeSpace>("NodeSpace", aDevices);
      return (IKernelAccess)createStub<IKernelAccess>("Kernel", NodeSpace).Node;
    }

    /// <summary>
    /// Gets the id of the node
    /// </summary>
    public Guid GlobalId { get; } = Guid.NewGuid();

    /// <summary>
    /// Gets the node to pass to the script
    /// </summary>
    public object Node { get; private set; }

    /// <summary>
    /// Gets the values passed to the node, in order
    /// </summary>
    public List<object> PassedValues { get; } = new List<object>();

    /// <summary>
    /// Gets the properties of the node
    /// </summary>
    public Dictionary<string, object> Properties { get; } = new Dictionary<string, object>();

    ///<see cref="DispatchProxy"/>
    protected override object Invoke(MethodInfo Method, object[] aArguments)
    {
      object nResult = null;
      switch (Method.Name)
      {
        case "get_GlobalId":
          nResult = GlobalId;
          break;

        case "get_Name":
          nResult = m_strName;
          break;

        case "get_NodeSpace":
          nResult = m_lstChildren.Single().Node;
          break;

        case "hasProperty":
          nResult = Properties.TryGetValue((string)aArguments[0], out object nProperty) &&
                    (aArguments.Length == 1 || Equals(nProperty, aArguments[1]));
          break;

        case "passValue":
          PassedValues.Add(aArguments[0]);
          break;

        case "queryNode":
          nResult = queryChild(aArguments[0]);
          break;

        case "queryOrWaitForNodeLocallyAsync":
          nResult = Task.FromResult(queryChild(aArguments[0]));
          break;

        default:
          throw new NotSupportedException($"The stub does not support '{Method.Name}'.");
      }
      return nResult;
    }

    //Creates the stub behind an interface
    private static TNodeStub createStub<TInterface>(string strName, params TNodeStub[] aChildren) where TInterface : class
    {
      TInterface Node = Create<TInterface, TNodeStub>();
      TNodeStub Stub = (TNodeStub)(object)Node;
      Stub.Node = Node;
      Stub.m_strName = strName;
      Stub.m_lstChildren.AddRange(aChildren);
      return Stub;
    }

    //Gets the first child that matches the query of the script
    private INode queryChild(object Query)
    {
      return m_lstChildren.Select(n => (INode)n.Node).FirstOrDefault(((Expression<Func<INode, bool>>)Query).Compile());
    }

    private readonly List<TNodeStub> m_lstChildren = new List<TNodeStub>();
    private string m_strName;
  }
}
