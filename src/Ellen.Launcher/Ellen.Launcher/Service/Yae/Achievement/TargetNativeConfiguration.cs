// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Ellen.Launcher.Service.Yae.Achievement;

public sealed class TargetNativeConfiguration
{
    public required uint StoreCmdId { get; init; }

    public required uint AchievementCmdId { get; init; }

    public required uint DoCmd { get; init; }

    public required uint UpdateNormalProperty { get; init; }

    public required uint NewString { get; init; }

    public required uint FindGameObject { get; init; }

    public required uint EventSystemUpdate { get; init; }

    public required uint SimulatePointerClick { get; init; }

    public required uint ToUInt16 { get; init; }

    public required uint TcpStatePtr { get; init; }

    public required uint SharedInfoPtr { get; init; }

    public required uint Decompress { get; init; }

    public static TargetNativeConfiguration Create(NativeConfiguration config, bool isOversea)
    {
        MethodRvaWrapper wrapper = config.MethodRva ?? throw new InvalidOperationException("Native configuration has no method RVA table.");
        MethodRva methodRva = (isOversea ? wrapper.Oversea : wrapper.Chinese)
            ?? throw new InvalidOperationException("Native configuration has no method RVA for the selected region.");

        return new()
        {
            StoreCmdId = config.StoreCmdId,
            AchievementCmdId = config.AchievementCmdId,

            // Method RVAs
            DoCmd = methodRva.DoCmd,
            UpdateNormalProperty = methodRva.UpdateNormalProperty,
            NewString = methodRva.NewString,
            FindGameObject = methodRva.FindGameObject,
            EventSystemUpdate = methodRva.EventSystemUpdate,
            SimulatePointerClick = methodRva.SimulatePointerClick,
            ToUInt16 = methodRva.SlotToUInt16,
            TcpStatePtr = methodRva.TcpStatePtr,
            SharedInfoPtr = methodRva.SharedInfoPtr,
            Decompress = methodRva.Decompress,
        };
    }
}