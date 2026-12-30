using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Runtime.Serialization;
using System.Threading;
using BelowZeroMods;
using HarmonyLib;
using LiteNetLib;
using Subnautica.API.Enums;
using Subnautica.Network.Core;
using Subnautica.Network.Extensions;
using Subnautica.Network.Models.Core;
using Subnautica.Network.Models.Server;
using Subnautica.Network.Models.Storage.Construction;
using Subnautica.Network.Models.Storage.World.Childrens;
using Subnautica.Network.Structures;
using Subnautica.Server.Core;
using Metadata=Subnautica.Network.Models.Metadata;
using Models=Subnautica.Network.Models.WorldEntity.DynamicEntityComponents;

internal static partial class Integration
{
    // No scene or save files. Use the actual patched 3.0.5 storage processor,
    // construction table, interaction locks, serializer and server broadcast.
    private static void LockerSession()
    {
        var h=new Harmony("bz.tests.lockerwire");
        h.CreateClassProcessor(typeof(LockerAuthority)).Patch();
        h.CreateClassProcessor(typeof(SortBulkHost)).Patch();
        h.CreateClassProcessor(typeof(MonitorHost)).Patch();
        var monitor=new Subnautica.Server.Processors.Building.MetadataRequestProcessor();
        var listeners=Enumerable.Range(0,3).Select(_=>new EventBasedNetListener()).ToArray();
        var nodes=listeners.Select(l=>new NetManager(l){IPv6Enabled=false,ChannelsCount=4,AutoRecycle=true,UpdateTime=2}).ToArray();
        var server=(Server)FormatterServices.GetUninitializedObject(typeof(Server));
        server.IsConnected=true;
        server.Players=new();
        server.Logices=(Logices)FormatterServices.GetUninitializedObject(typeof(Logices));
        server.Logices.Interact=new();
        server.Logices.Storage=new();
        server.Storages=(Storages)FormatterServices.GetUninitializedObject(typeof(Storages));
        server.Storages.Construction=new(){Storage=new Construction()};
        AccessTools.Property(typeof(Server),"NetworkServer").SetValue(server,nodes[0]);
        Server.Instance=server;
        bool debug=Server.DEBUG;
        Server.DEBUG=false;
        var settings=AccessTools.Field(typeof(Runtime),"local");
        var before=settings.GetValue(null);
        settings.SetValue(null,Rules.Default);
        var clients=new[]{new List<NetworkPacket>(),new List<NetworkPacket>()};
        var native=new Subnautica.Server.Processors.Metadata.StorageProcessor();
        var processorOutcomes=new List<bool>();
        var units=server.Storages.Construction.Storage.Constructions;
        ConstructionItem Build(string id,TechType recipe)
        {
            var placed=new ConstructionItem{UniqueId=id,BaseId="base",PlacePosition=new ZeroVector3(0,0,0),
                ConstructedAmount=1f,TechType=recipe};
            WorkshopHost.Store(placed);
            units.Add(id,placed);
            return placed;
        }
        var target=Build("locker",Workshop.StandingTarget);
        var bin=(Metadata.StorageContainer)target.Component;
        string original=bin.Sign.Text;
        listeners[0].ConnectionRequestEvent+=r=>r.AcceptIfKey("BZ test");
        listeners[0].PeerConnectedEvent+=peer=>{
            string id=peer.ToString();
            server.Players.Add(id,new AuthorizationProfile{IpPortAddress=id,NetPeer=peer,UniqueId=id,
                PlayerId=(byte)(server.Players.Count+1),Health=90,SubrootId="base",InventoryItems=Metadata.StorageContainer.Create(2,2),
                IsAuthorized=true,IsFullConnected=true,Position=new ZeroVector3(1,1,1)});
        };
        listeners[0].NetworkReceiveEvent+=(peer,reader,channel,delivery)=>{
            var request=(MetadataComponentArgs)NetworkTools.Deserialize<NetworkPacket>(reader.GetRemainingBytesSegment());
            Check(channel==request.ChannelId && delivery==DeliveryMethod.ReliableOrdered,"ordered locker request");
            var user=server.Players[peer.ToString()];
            if(MonitorItems.IsScreen(request.TechType))
            {
                processorOutcomes.Add(monitor.OnExecute(user,request));
                return;
            }
            request.TechType=target.TechType;
            processorOutcomes.Add(native.OnDataReceived(user,request,target));
        };
        for(int i=1;i<=2;i++)
        {
            var received=clients[i-1];
            listeners[i].NetworkReceiveEvent+=(_,reader,channel,delivery)=>{
                var packet=NetworkTools.Deserialize<NetworkPacket>(reader.GetRemainingBytesSegment());
                Check(channel==packet.ChannelId && delivery==DeliveryMethod.ReliableOrdered,"ordered response");
                received.Add(packet);
            };
        }
        void Await(Func<bool> test,string name)
        {
            var timer=Stopwatch.StartNew();
            while(!test() && timer.ElapsedMilliseconds<4000)
            {
                foreach(var n in nodes) n.PollEvents();
                Thread.Sleep(3);
            }
            Check(test(),name);
        }
        void Send(int node,string data)
        {
            var request=new MetadataComponentArgs{UniqueId=target.UniqueId,SecretTechType=TechType.Sign,
                Component=new Metadata.Sign{Text=data,IsSave=true}};
            nodes[node].FirstPeer.Send(request.Serialize(),request.ChannelId,request.DeliveryMethod);
        }
        string Text(NetworkPacket packet)=>((Metadata.Sign)((MetadataComponentArgs)packet).Component).Text;
        try
        {
            foreach(var node in nodes) Check(node.Start(IPAddress.Loopback,IPAddress.IPv6Loopback,0),"local node");
            for(int i=1;i<=2;i++)
            {
                nodes[i].Connect("127.0.0.1",nodes[0].LocalPort,"BZ test");
                Await(()=>server.Players.Count==i && nodes[i].ConnectedPeersCount==1,"locker guest joined");
                if(i==1) server.Logices.Interact.List[server.Players.Keys.Single()]=target.UniqueId;
            }
            var clockPlayer = server.Players.Values.First();
            var clockPeer = clockPlayer.NetPeer;
            Check(SortBulkHost.HostHeartbeat(server,clockPeer)==null,"guest heartbeat cannot trigger work");
            clockPlayer.IsHost = true;
            Check(ReferenceEquals(SortBulkHost.HostHeartbeat(server,clockPeer),clockPlayer),
                "connected in-process host can keep storage moving without movement packets");
            clockPlayer.IsFullConnected = false;
            Check(SortBulkHost.HostHeartbeat(server,clockPeer)==null,"loading host heartbeat ignored");
            clockPlayer.IsFullConnected = true;
            clockPlayer.IsAuthorized = false;
            Check(SortBulkHost.HostHeartbeat(server,clockPeer)==null,"unauthorized heartbeat ignored");
            clockPlayer.IsAuthorized = true;
            clockPlayer.NetPeer = server.Players.Values.Last().NetPeer;
            Check(SortBulkHost.HostHeartbeat(server,clockPeer)==null &&
                SortBulkHost.HostHeartbeat(server,nodes[1].FirstPeer)==null,"stale and foreign peer ignored");
            clockPlayer.NetPeer = clockPeer;
            clockPlayer.IsHost = false;
            var edit=LockerProfile.Decode(original);
            edit.Name="Étain";
            edit.Colors[2]="F0CF44";
            edit.Filters.Add((int)TechType.Quartz);
            string request=edit.Encode();
            Send(1,request);
            Await(()=>clients[0].Count==1,"rejected guest gets current settings");
            Check(!processorOutcomes.Single() && Text(clients[0][0])==original && clients[1].Count==0 && bin.Sign.Text==original,
                "guest cannot commit under host-only rules");
            settings.SetValue(null,Rules.Default.With(Key.LockerEdits,1));
            Send(2,request);
            Await(()=>processorOutcomes.Count==2,"guest without storage lock");
            Check(!processorOutcomes[1] && bin.Sign.Text==original,"other player owns locker");
            Send(1,request);
            Await(()=>clients[0].Count==2 && clients[1].Count==1,"edit echo to writer and other guest");
            Check(processorOutcomes[2] && Text(clients[0][1])==bin.Sign.Text && Text(clients[1][0])==bin.Sign.Text &&
                LockerProfile.Decode(bin.Sign.Text) is {Revision:1,Name:"Étain"} p && p.Colors[2]=="F0CF44" &&
                p.Filters.Contains((int)TechType.Quartz),"single host revision for both guests");
            Send(1,request);
            Send(1,"SORT");
            Await(()=>clients[0].Count==4,"stale request and ordinary sign rollback");
            Check(processorOutcomes.Skip(3).All(v=>!v) && clients[1].Count==1 &&
                clients[0].Skip(2).All(x=>Text(x)==bin.Sign.Text),"no bypass via sign or stale request");
            server.Logices.Interact.List.Clear();
            foreach(var c in clients) c.Clear();
            var buffer=Build("unloader",Workshop.Unloader);
            var cargo=Metadata.StorageContainer.Create(6,4);
            cargo.AddItem(new Metadata.StorageItem{ItemId="cargo",TechType=TechType.Quartz,Size=11,Item=new byte[]{23,47}});
            var bay=new ConstructionItem{UniqueId="bay",TechType=TechType.BaseMoonpool,BaseId=target.BaseId,
                PlacePosition=target.PlacePosition,ConstructedAmount=1,Component=new Metadata.BaseMoonpool{
                    IsDocked=true,VehicleId="prawn",Vehicle=new WorldDynamicEntity{UniqueId="prawn",TechType=TechType.Exosuit,
                        Component=new Models.Exosuit{StorageContainer=cargo}}}};
            units.Add(bay.UniqueId,bay);
            void SendAll(NetworkPacket packet)=>Server.SendPacketToAllClient(packet,true);
            Check(DockUnload.Sweep(bay,units.Values,new Dictionary<string,string>(),_=>null,10,_=>false,
                server.Logices.Storage,SendAll),"unload into buffer");
            Check(SortBulkHost.Sweep(buffer,units.Values,10,_=>false,server.Logices.Storage,SendAll,Runtime.Current),
                "forward to configured standing locker");
            Await(()=>clients.All(c=>c.Count==4),"both guests received four ordered updates");
            foreach(var guest in clients)
            {
                Check(guest[0] is ExosuitStorageArgs {UniqueId:"prawn"} &&
                    guest.Skip(1).Cast<MetadataComponentArgs>().Select(a=>a.UniqueId).SequenceEqual(new[]{"unloader","unloader","locker"}) &&
                    guest.Skip(1).Cast<MetadataComponentArgs>().Select(a=>((Metadata.StorageLocker)a.Component).IsAdded)
                        .SequenceEqual(new[]{true,false,true}),"debit, credit, debit, credit");
                Check(guest.All(packet=>packet.GetPacketOwnerId()==0) && guest.Skip(1).Cast<MetadataComponentArgs>()
                    .All(a=>((Metadata.StorageLocker)a.Component).WorldPickupItem.GetItemId()=="cargo"),"same item on both guests");
            }
            var reload=NetworkTools.Deserialize<Construction>(NetworkTools.Serialize(server.Storages.Construction.Storage));
            var final=(Metadata.StorageContainer)reload.Constructions["locker"].Component;
            Check(final.Sign.Text==bin.Sign.Text && final.Items.Single().ItemId=="cargo" &&
                final.Items.Single().Item[1]==47 && cargo.Items.Count==0 && ((Metadata.StorageContainer)buffer.Component).Items.Count==0,
                "host reload preserves exactly one item and profile");

            var home=System.IO.Path.Combine(Scratch,"screen-loop-"+Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(home);
            VortexPolicy.Bind(ModSet.Capture(home).WithFiles(new Dictionary<string,byte[]>{
                {VortexPolicy.Path,VortexPolicy.Encode(new[]{"ResourceMonitor"})}}));
            var display=Build("wall",MonitorItems.Small);
            foreach(var c in clients)c.Clear();
            processorOutcomes.Clear();
            void Click(int peer,string data)
            {
                var msg=MonitorHost.Packet(display.UniqueId,display.TechType,data);
                nodes[peer].FirstPeer.Send(msg.Serialize(),msg.ChannelId,msg.DeliveryMethod);
            }
            string Reply(int index,MonitorHost.Result status,int remaining)
            {
                var packet=(MetadataComponentArgs)clients[0][index];
                Check(MonitorHost.Read(Text(packet),out var code,out var result,out var rows) && result==status &&
                    (remaining==0?rows.Count==0:rows[TechType.Quartz]==remaining),"stock reply "+status);
                AccessTools.Field(typeof(ResourceScreen),"waiting").SetValue(null,display.UniqueId);
                var receiver=new Subnautica.Client.Synchronizations.Processors.Building.MetadataRequestProcessor();
                Check(receiver.OnDataReceived(packet) && AccessTools.Field(typeof(ResourceScreen),"response").GetValue(null)!=null,
                    "client received targeted display data");
                AccessTools.Field(typeof(ResourceScreen),"response").SetValue(null,null);
                return code+"|"+(int)TechType.Quartz;
            }
            Click(1,"list");
            Await(()=>clients[0].Count==1,"monitor initial reply");
            string ask=Reply(0,MonitorHost.Result.Ready,1);
            Check(clients[1].Count==0,"no private reply to other guest");
            settings.SetValue(null,Rules.Default.With(Key.MonitorTake,0));
            Thread.Sleep(150);
            Click(1,ask);
            Await(()=>clients[0].Count==2,"host turned off withdrawals after showing stock");
            ask=Reply(1,MonitorHost.Result.ReadOnly,1);
            Check(bin.Items.Count==1 && clients[1].Count==0,"read-only view leaves locker alone");
            settings.SetValue(null,Rules.Default);
            Click(2,ask);
            Await(()=>clients[1].Count==1,"another guest cannot reuse an offer");
            Check(MonitorHost.Read(Text(clients[1][0]),out _,out var denied,out _) && denied==MonitorHost.Result.Changed &&
                bin.Items.Count==1,"receipt bound to requesting player");
            Thread.Sleep(150);
            Click(1,ask);
            Await(()=>clients[0].Count==4 && clients[1].Count==2,"one native pickup to each guest and one private reply");
            Reply(3,MonitorHost.Result.Taken,0);
            foreach(var change in new[]{clients[0][2],clients[1][1]})
                Check(change.GetPacketOwnerId()==1 && change is MetadataComponentArgs{UniqueId:"locker",Component:Metadata.StorageLocker move} &&
                    !move.IsAdded && move.WorldPickupItem.GetItemId()=="cargo","both peers see the same debit and owner");
            var inventory=server.Players.Values.Single(p=>p.PlayerId==1).InventoryItems;
            Check(inventory.Items.Single().Item[1]==47 && bin.Items.Count==0 &&
                server.Players.Values.Single(p=>p.PlayerId==2).InventoryItems.Items.Count==0,"one byte-preserving move");
            Thread.Sleep(150);
            Click(1,ask);
            Await(()=>clients[0].Count==5,"stale request reply");
            Reply(4,MonitorHost.Result.Changed,0);
            var finalBase=NetworkTools.Deserialize<Construction>(NetworkTools.Serialize(server.Storages.Construction.Storage));
            Check(clients[1].Count==2 && inventory.Items.Count==1 &&
                finalBase.Constructions["wall"].TechType==MonitorItems.Small &&
                ((Metadata.StorageContainer)finalBase.Constructions["locker"].Component).Items.Count==0,"no duplicate after save");
            Console.WriteLine("PASS BZ MP monitor loopback with two guests, live rule change, rejected replay, native pickup and reload");
        }
        finally
        {
            foreach(var n in nodes) n.Stop();
            VortexPolicy.Bind(null);
            Server.Instance=null;
            Server.DEBUG=debug;
            settings.SetValue(null,before);
            h.UnpatchAll(h.Id);
        }
    }
}
