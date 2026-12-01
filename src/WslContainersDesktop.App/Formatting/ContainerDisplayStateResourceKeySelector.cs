// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using WslContainersDesktop.Domain;
using WslContainersDesktop_App.State;

namespace WslContainersDesktop_App.Formatting;

/// <summary>
/// <see cref="ContainerRowDisplayState"/>（実際の状態＋進行中の操作種別）に対応するリソースキーを選択する
/// 純粋ロジック。ローカライズ済みテキストはComponentがリソースから取得する。
/// </summary>
public static class ContainerDisplayStateResourceKeySelector
{
    public static string GetResourceKey(ContainerRowDisplayState displayState) => displayState.PendingOperation switch
    {
        ContainerRowOperation.Starting => "ContainerState_Starting",
        ContainerRowOperation.Stopping => "ContainerState_Stopping",
        ContainerRowOperation.Restarting => "ContainerState_Restarting",
        ContainerRowOperation.Deleting => "ContainerState_Deleting",
        _ => displayState.State switch
        {
            ContainerState.Running => "ContainerState_Running",
            ContainerState.Stopped => "ContainerState_Stopped",
            _ => string.Empty,
        },
    };
}
