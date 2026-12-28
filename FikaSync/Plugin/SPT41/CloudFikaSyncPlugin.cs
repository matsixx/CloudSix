// CloudSix - clouds for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using System.IO;
using System.Runtime.CompilerServices;
using BepInEx;
using BepInEx.Bootstrap;

namespace CloudSixFikaSync
{
    // The plugin only looks whether FIKA is there and then starts the sync in CloudSix-FikaSync.Core.dll. Nothing here may name one of
    // FIKA's types, not even in a field or an attribute: this DLL is also loaded without FIKA, and the game's JSON library and other
    // mods go through all types of every loaded DLL. BepInEx leaves the Core DLL alone, because there is no plugin in it.
    [BepInPlugin("com.matsix.cloudsix.fikasync", "CloudSix FIKA Sync", ModVersion.Text)]
    [BepInDependency("com.fika.core", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("com.matsix.cloudsix", BepInDependency.DependencyFlags.HardDependency)]
    public class CloudFikaSyncPlugin : BaseUnityPlugin
    {
        private const string CoreFile = "CloudSix-FikaSync.Core.dll";

        private void Awake()
        {
            if (!Chainloader.PluginInfos.ContainsKey("com.fika.core"))
            {
                Logger.LogInfo("No FIKA here, nothing to sync.");
                return;
            }
            if (!File.Exists(Path.Combine(Path.GetDirectoryName(typeof(CloudFikaSyncPlugin).Assembly.Location), CoreFile)))
            {
                string problem = $"{CoreFile} is missing next to CloudSix-FikaSync.dll: copy both, or everyone in co-op sees other clouds";
                Logger.LogError(problem);
                Chainloader.DependencyErrors.Add(problem);   // SPT shows these in the main menu
                return;
            }
            StartSync();
        }

        // A method of its own: the Core DLL is loaded when this is first called
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void StartSync() => CloudFikaSyncCore.Start(gameObject, Logger);
    }
}
