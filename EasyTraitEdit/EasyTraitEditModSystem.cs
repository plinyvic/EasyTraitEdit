using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Vintagestory.API.Client;
using Vintagestory.API.Server;
using Vintagestory.API.Config;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.GameContent;

namespace EasyTraitEdit;

public struct PlayerTraits
{
    public List<string> ExtraTraits { get; set; } = new();
    public List<string> ClassTraits { get; set; } = new();

    public PlayerTraits()
    {
        
    }
}

public class EasyTraitEditModSystem : ModSystem
{
    private ICoreServerAPI ServerAPI { get; set; }
    
    public override bool ShouldLoad(EnumAppSide forSide)
    {
        return forSide is EnumAppSide.Server;
    }

    public override void StartServerSide(ICoreServerAPI api)
    {
        ServerAPI = api;

        PlayersArgParser playersArgParser = new PlayersArgParser("player", ServerAPI, true);
        StringArgParser traitNameParser = new StringArgParser("trait", true);
        
        base.StartServerSide(ServerAPI);
        
        // Register listTraits command
        api.ChatCommands.Create("listAllTraits")
            .WithDescription("List all traits that can be applied to players.")
            .RequiresPrivilege(Privilege.commandplayer)
            .HandleWith(HandleListAllTraitsCommand);
        
        // Register listCurrentTraits command
        api.ChatCommands.Create("listCurrentTraits")
            .WithDescription("List traits currently applied to a player.")
            .RequiresPrivilege(Privilege.commandplayer)
            .WithArgs(playersArgParser)
            .HandleWith(HandleListCurrentTraitsCommand);

        // Register grantTrait command
        api.ChatCommands.Create("grantTrait")
            .WithDescription("Grant a trait to a player.")
            .RequiresPrivilege(Privilege.commandplayer)
            .WithArgs(playersArgParser, traitNameParser)
            .HandleWith(GrantTraitCommand);

        // Register revokeTrait command
        api.ChatCommands.Create("revokeTrait")
            .WithDescription("Revoke a trait from a player.")
            .RequiresPrivilege(Privilege.commandplayer)
            .WithArgs(playersArgParser, traitNameParser)
            .HandleWith(RevokeTraitCommand);
    }

    /// <summary>
    /// Uses reflection to call the private CharacterSystem method applyTraitAttributes().
    /// This applies any attributes as a result of trait changes.
    /// </summary>
    /// <param name="characterSystem"></param>
    /// <param name="eplr"></param>
    private void ApplyTraitAttributes(CharacterSystem characterSystem, EntityPlayer eplr)
    {
        MethodInfo? applyTraitAttributesMethod =
            typeof(CharacterSystem).GetMethod("applyTraitAttributes", BindingFlags.NonPublic | BindingFlags.Instance);

        if (applyTraitAttributesMethod is null)
        {
            ServerAPI.Logger.Error($"Method CharacterSystem.applyTraitAttributes could not be found.");
            return;
        }

        applyTraitAttributesMethod.Invoke(characterSystem, [eplr]);
    }

    /// <summary>
    /// Get extra and class traits from target player.
    /// </summary>
    /// <param name="characterSystem"></param>
    /// <param name="player"></param>
    /// <returns></returns>
    private PlayerTraits GetPlayerTraits(CharacterSystem characterSystem, EntityPlayer player)
    {
        PlayerTraits playerTraits = new PlayerTraits();
        string[]? extraTraits = player.WatchedAttributes.GetStringArray("extraTraits");
        CharacterClass? characterClass = ServerAPI.ModLoader.GetModSystem<CharacterSystem>().characterClassesByCode.GetValueOrDefault(player.WatchedAttributes.GetString("characterClass", null));
        if (extraTraits is not null)
        {
            //playerTraits.ExtraTraits = extraTraits.ToList();
            playerTraits.ExtraTraits.AddRange(extraTraits);
        }
        if (characterClass is not null)
        {
            playerTraits.ClassTraits.AddRange(characterClass.Traits);
        }

        return playerTraits;
    }
    
    private TextCommandResult HandleListAllTraitsCommand(TextCommandCallingArgs args)
    {
        string traitsString = "Available traits: \n";
        var characterSystem = ServerAPI.ModLoader.GetModSystem<CharacterSystem>();
        foreach (var trait in characterSystem.traits)
        {
            traitsString += $"{trait.Code} \n";
        }
        return TextCommandResult.Success(traitsString);
    }

    private TextCommandResult HandleListCurrentTraitsCommand(TextCommandCallingArgs args)
    {
        // validate player
        PlayerUidName testPlayer = (args.Parsers[0].GetValue() as PlayerUidName[])!.First();
        EntityPlayer? player = ServerAPI.Server.Players.SingleOrDefault(arg =>
            arg.PlayerName == testPlayer.Name || arg.PlayerUID == testPlayer.Uid)?.Entity;
        if (player is null)
        {
            return TextCommandResult.Error($"{testPlayer.Name} is not a valid player identifier.");
        }
        
        PlayerTraits traits = GetPlayerTraits(ServerAPI.ModLoader.GetModSystem<CharacterSystem>(), player);
        
        // format return string
        string returnText = $"Player {player.Player.PlayerName} has these traits: \n";
        foreach (string trait in traits.ClassTraits)
        {
            returnText += $"{trait} (class trait)\n";
        }
        foreach (string trait in traits.ExtraTraits)
        {
            returnText += $"{trait}\n";
        }
        
        return TextCommandResult.Success(returnText);
    }

    private TextCommandResult GrantTraitCommand(TextCommandCallingArgs args)
    {
        // validate player arg
        PlayerUidName testPlayer = (args.Parsers[0].GetValue() as PlayerUidName[])!.First();
        EntityPlayer? player = ServerAPI.Server.Players.SingleOrDefault(arg =>
            arg.PlayerName == testPlayer.Name || arg.PlayerUID == testPlayer.Uid)?.Entity;
        if (player is null)
        {
            return TextCommandResult.Error($"{testPlayer.Name} is not a valid player identifier.");
        }
        
        // validate trait arg
        CharacterSystem characterSystem = ServerAPI.ModLoader.GetModSystem<CharacterSystem>();
        var traitArg = args.Parsers[1].GetValue() as string;
        var trait = characterSystem.TraitsByCode
            .GetValueOrDefault(traitArg);
        if (trait is null)
        {
            return TextCommandResult.Error($"{traitArg} is not a valid trait.");
        }
        
        // check if player already has this trait
        PlayerTraits playerTraits = GetPlayerTraits(characterSystem, player);
        if (playerTraits.ExtraTraits.Contains(trait.Code) || playerTraits.ClassTraits.Contains(trait.Code))
        {
            return TextCommandResult.Error($"Player {player.Player.PlayerName} already has trait {trait.Code}.");
        }

        // grant trait
        List<string> newExtraTraits = new();
        newExtraTraits.AddRange(playerTraits.ExtraTraits);
        newExtraTraits.Add(trait.Code);
        player.WatchedAttributes.SetStringArray("extraTraits", newExtraTraits.ToArray());
        player.WatchedAttributes.MarkPathDirty("extraTraits");
        ApplyTraitAttributes(characterSystem, player);
        
        return TextCommandResult.Success($"Granted trait {trait.Code} to player {player.Player.PlayerName}");
    }

    private TextCommandResult RevokeTraitCommand(TextCommandCallingArgs args)
    {
        // validate player arg
        PlayerUidName testPlayer = (args.Parsers[0].GetValue() as PlayerUidName[])!.First();
        EntityPlayer? player = ServerAPI.Server.Players.SingleOrDefault(arg =>
            arg.PlayerName == testPlayer.Name || arg.PlayerUID == testPlayer.Uid)?.Entity;
        if (player is null)
        {
            return TextCommandResult.Error($"{testPlayer.Name} is not a valid player identifier.");
        }
        
        // validate trait arg
        CharacterSystem characterSystem = ServerAPI.ModLoader.GetModSystem<CharacterSystem>();
        var traitArg = args.Parsers[1].GetValue() as string;
        var trait = characterSystem.TraitsByCode
            .GetValueOrDefault(traitArg);
        if (trait is null)
        {
            return TextCommandResult.Error($"{traitArg} is not a valid trait.");
        }
        
        PlayerTraits playerTraits = GetPlayerTraits(characterSystem, player);
        
        // check if player received trait from class
        if (playerTraits.ClassTraits.Contains(trait.Code))
        {
            return TextCommandResult.Error($"Cannot remove trait {trait.Code} as it is a class trait.");
        }
        
        // check if player is missing trait in extraTraits
        if (!playerTraits.ExtraTraits.Contains(trait.Code))
        {
            return TextCommandResult.Error($"Player {player.Player.PlayerName} does not have trait {trait.Code}.");
        }

        // revoke trait
        List<string> newExtraTraits = new();
        newExtraTraits.AddRange(playerTraits.ExtraTraits);
        newExtraTraits.Remove(trait.Code);
        player.WatchedAttributes.SetStringArray("extraTraits", newExtraTraits.ToArray());
        player.WatchedAttributes.MarkPathDirty("extraTraits");
        ApplyTraitAttributes(characterSystem, player);
        
        return TextCommandResult.Success($"Revoked trait {trait.Code} from player {player.Player.PlayerName}");
    }
}