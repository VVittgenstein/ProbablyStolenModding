namespace F5ForceSave
{
    // Generated from unrestricted public fields. Adapters, private fields,
    // subclasses and conversions keep using the normal snapshot path.
    // The fields stand in groups of 25, each in a method of its own. With all
    // the names in one method, one VirusTotal engine (APEX) reported the DLL.
    internal static class CustomerFields
    {
        private static bool Field<T>(ref T field, bool write, ref object value)
        {
            if (!write) value = field;
            else if (value is T typed) field = typed;
            else if (value == null && !typeof(T).IsValueType) field = default;
            else return false;
            return true;
        }

        private static bool StoreClient1(StoreClient x, string name, bool write, ref object value)
        {
            switch (name)
            {
                case "displayName": return Field(ref x.displayName, write, ref value);
                case "identifier": return Field(ref x.identifier, write, ref value);
                case "sourceModId": return Field(ref x.sourceModId, write, ref value);
                case "spriteName": return Field(ref x.spriteName, write, ref value);
                case "possibleSprites": return Field(ref x.possibleSprites, write, ref value);
                case "clientCash": return Field(ref x.clientCash, write, ref value);
                case "useClientBudget": return Field(ref x.useClientBudget, write, ref value);
                case "buyPriceModifier": return Field(ref x.buyPriceModifier, write, ref value);
                case "sellPriceModifier": return Field(ref x.sellPriceModifier, write, ref value);
                case "clientBuyingTagList": return Field(ref x.clientBuyingTagList, write, ref value);
                case "clientBuyingIdList": return Field(ref x.clientBuyingIdList, write, ref value);
                case "clientBlackTagList": return Field(ref x.clientBlackTagList, write, ref value);
                case "clientBlackIdList": return Field(ref x.clientBlackIdList, write, ref value);
                case "dismissable": return Field(ref x.dismissable, write, ref value);
                case "arrestable": return Field(ref x.arrestable, write, ref value);
                case "nonDismissableArrestable": return Field(ref x.nonDismissableArrestable, write, ref value);
                case "nonShootable": return Field(ref x.nonShootable, write, ref value);
                case "mainDialogue": return Field(ref x.mainDialogue, write, ref value);
                case "isMainDialogueStarted": return Field(ref x.isMainDialogueStarted, write, ref value);
                case "acceptDealDialogue": return Field(ref x.acceptDealDialogue, write, ref value);
                case "acceptDealDialoguePlayed": return Field(ref x.acceptDealDialoguePlayed, write, ref value);
                case "acceptDealDialogueLastLine": return Field(ref x.acceptDealDialogueLastLine, write, ref value);
                case "placedWrongItemWhenSellingToDialogue": return Field(ref x.placedWrongItemWhenSellingToDialogue, write, ref value);
                case "placeRightItemWhenSellingToDialogue": return Field(ref x.placeRightItemWhenSellingToDialogue, write, ref value);
                case "allDoneDialogue": return Field(ref x.allDoneDialogue, write, ref value);
                default: return false;
            }
        }

        private static bool StoreClient2(StoreClient x, string name, bool write, ref object value)
        {
            switch (name)
            {
                case "repeatDialogue": return Field(ref x.repeatDialogue, write, ref value);
                case "interogationDialogue": return Field(ref x.interogationDialogue, write, ref value);
                case "glasseDialogue": return Field(ref x.glasseDialogue, write, ref value);
                case "customOnArrestDialogue": return Field(ref x.customOnArrestDialogue, write, ref value);
                case "isIntroduced": return Field(ref x.isIntroduced, write, ref value);
                case "barterOffer": return Field(ref x.barterOffer, write, ref value);
                case "procurementData": return Field(ref x.procurementData, write, ref value);
                case "isBusinessComplete": return Field(ref x.isBusinessComplete, write, ref value);
                case "serviceCost": return Field(ref x.serviceCost, write, ref value);
                case "isOfferWholesale": return Field(ref x.isOfferWholesale, write, ref value);
                case "wholesaleDiscount": return Field(ref x.wholesaleDiscount, write, ref value);
                case "isRegularSellDisable": return Field(ref x.isRegularSellDisable, write, ref value);
                case "isRequireVariety": return Field(ref x.isRequireVariety, write, ref value);
                case "varietyTrackingList": return Field(ref x.varietyTrackingList, write, ref value);
                case "cooldown": return Field(ref x.cooldown, write, ref value);
                case "cooldownStartsOnArrival": return Field(ref x.cooldownStartsOnArrival, write, ref value);
                case "canClientExposeFeature": return Field(ref x.canClientExposeFeature, write, ref value);
                case "onItemAddedToWeighted": return Field(ref x.onItemAddedToWeighted, write, ref value);
                case "onItemAddedToClient": return Field(ref x.onItemAddedToClient, write, ref value);
                case "OnItemAddedToShowcase": return Field(ref x.OnItemAddedToShowcase, write, ref value);
                case "onItemRemovedToWeighted": return Field(ref x.onItemRemovedToWeighted, write, ref value);
                case "onItemAddedToCounters": return Field(ref x.onItemAddedToCounters, write, ref value);
                case "onItemRemovedToCounters": return Field(ref x.onItemRemovedToCounters, write, ref value);
                case "onItemSold": return Field(ref x.onItemSold, write, ref value);
                case "onItemBought": return Field(ref x.onItemBought, write, ref value);
                default: return false;
            }
        }

        private static bool StoreClient3(StoreClient x, string name, bool write, ref object value)
        {
            switch (name)
            {
                case "onDealAccepted": return Field(ref x.onDealAccepted, write, ref value);
                case "OnArrival": return Field(ref x.OnArrival, write, ref value);
                case "OnDismiss": return Field(ref x.OnDismiss, write, ref value);
                case "tryInterceptDismiss": return Field(ref x.tryInterceptDismiss, write, ref value);
                case "tryInterceptReport": return Field(ref x.tryInterceptReport, write, ref value);
                case "holsterResumesDialogue": return Field(ref x.holsterResumesDialogue, write, ref value);
                case "unholsterDialogue": return Field(ref x.unholsterDialogue, write, ref value);
                case "shotCountsAsCapture": return Field(ref x.shotCountsAsCapture, write, ref value);
                case "shotCaptureDialogue": return Field(ref x.shotCaptureDialogue, write, ref value);
                case "survivesShot": return Field(ref x.survivesShot, write, ref value);
                case "shotSurvivedDialogue": return Field(ref x.shotSurvivedDialogue, write, ref value);
                case "forceShootable": return Field(ref x.forceShootable, write, ref value);
                case "onShotDead": return Field(ref x.onShotDead, write, ref value);
                case "onShotSurvived": return Field(ref x.onShotSurvived, write, ref value);
                case "clientNegociationCheck": return Field(ref x.clientNegociationCheck, write, ref value);
                case "clientFaction": return Field(ref x.clientFaction, write, ref value);
                case "bubbleColor": return Field(ref x.bubbleColor, write, ref value);
                case "tag": return Field(ref x.tag, write, ref value);
                case "isSecurity": return Field(ref x.isSecurity, write, ref value);
                case "isSentenceOfficer": return Field(ref x.isSentenceOfficer, write, ref value);
                case "isWanted": return Field(ref x.isWanted, write, ref value);
                case "wantedPosterId": return Field(ref x.wantedPosterId, write, ref value);
                case "realName": return Field(ref x.realName, write, ref value);
                case "reportReward": return Field(ref x.reportReward, write, ref value);
                case "reputationPenalty": return Field(ref x.reputationPenalty, write, ref value);
                default: return false;
            }
        }

        private static bool StoreClient4(StoreClient x, string name, bool write, ref object value)
        {
            switch (name)
            {
                case "reportDegradesFaction": return Field(ref x.reportDegradesFaction, write, ref value);
                case "reportImprovesFaction": return Field(ref x.reportImprovesFaction, write, ref value);
                case "isStealthWanted": return Field(ref x.isStealthWanted, write, ref value);
                case "onCaptureAction": return Field(ref x.onCaptureAction, write, ref value);
                case "onReportAction": return Field(ref x.onReportAction, write, ref value);
                case "budgetConversionRate": return Field(ref x.budgetConversionRate, write, ref value);
                case "clientImpatience": return Field(ref x.clientImpatience, write, ref value);
                case "reported": return Field(ref x.reported, write, ref value);
                case "isMultiBuyDisabled": return Field(ref x.isMultiBuyDisabled, write, ref value);
                case "clientItemFeatureBuying": return Field(ref x.clientItemFeatureBuying, write, ref value);
                case "chargesContrabandMarkup": return Field(ref x.chargesContrabandMarkup, write, ref value);
                case "donatedValueFunc": return Field(ref x.donatedValueFunc, write, ref value);
                case "acceptRetailMarkup": return Field(ref x.acceptRetailMarkup, write, ref value);
                case "perfumeInfluence": return Field(ref x.perfumeInfluence, write, ref value);
                case "isNoContributeToEvidence": return Field(ref x.isNoContributeToEvidence, write, ref value);
                case "tradeReputationMultiplier": return Field(ref x.tradeReputationMultiplier, write, ref value);
                case "sellTradeRepMultiplierOverride": return Field(ref x.sellTradeRepMultiplierOverride, write, ref value);
                case "buyTradeRepMultiplierOverride": return Field(ref x.buyTradeRepMultiplierOverride, write, ref value);
                case "gunOrderData": return Field(ref x.gunOrderData, write, ref value);
                case "noAcceptingContraband": return Field(ref x.noAcceptingContraband, write, ref value);
                case "AcceptingContrabandOverride": return Field(ref x.AcceptingContrabandOverride, write, ref value);
                case "IsPersonalConsumption": return Field(ref x.IsPersonalConsumption, write, ref value);
                case "IsClientAddict": return Field(ref x.IsClientAddict, write, ref value);
                case "CanReturn": return Field(ref x.CanReturn, write, ref value);
                case "CanReturnAsBuyer": return Field(ref x.CanReturnAsBuyer, write, ref value);
                default: return false;
            }
        }

        private static bool StoreClient5(StoreClient x, string name, bool write, ref object value)
        {
            switch (name)
            {
                case "CanExposeChem": return Field(ref x.CanExposeChem, write, ref value);
                case "resumeAfterConfrontDialogue": return Field(ref x.resumeAfterConfrontDialogue, write, ref value);
                case "refusesHazardousWaterLabel": return Field(ref x.refusesHazardousWaterLabel, write, ref value);
                case "alwaysFeedback": return Field(ref x.alwaysFeedback, write, ref value);
                case "acceptedChemicalProductGrade": return Field(ref x.acceptedChemicalProductGrade, write, ref value);
                case "hirelingData": return Field(ref x.hirelingData, write, ref value);
                case "isLazyInspector": return Field(ref x.isLazyInspector, write, ref value);
                case "isAug": return Field(ref x.isAug, write, ref value);
                case "augTier": return Field(ref x.augTier, write, ref value);
                case "isAugScanned": return Field(ref x.isAugScanned, write, ref value);
                case "augIdleTell": return Field(ref x.augIdleTell, write, ref value);
                case "attractedItemId": return Field(ref x.attractedItemId, write, ref value);
                case "attractedType": return Field(ref x.attractedType, write, ref value);
                case "eventSourceId": return Field(ref x.eventSourceId, write, ref value);
                case "alwaysRejectBadBargain": return Field(ref x.alwaysRejectBadBargain, write, ref value);
                case "isBargainAvailable": return Field(ref x.isBargainAvailable, write, ref value);
                case "staysAfterFailedBargain": return Field(ref x.staysAfterFailedBargain, write, ref value);
                case "clientIntent": return Field(ref x.clientIntent, write, ref value);
                default: return false;
            }
        }

        private static bool Dialogue1(Dialogue x, string name, bool write, ref object value)
        {
            switch (name)
            {
                case "title": return Field(ref x.title, write, ref value);
                case "text": return Field(ref x.text, write, ref value);
                case "plainText": return Field(ref x.plainText, write, ref value);
                case "portrait": return Field(ref x.portrait, write, ref value);
                case "seenTimes": return Field(ref x.seenTimes, write, ref value);
                case "isDisabledFunc": return Field(ref x.isDisabledFunc, write, ref value);
                case "isHiddenFunc": return Field(ref x.isHiddenFunc, write, ref value);
                case "forceDisabled": return Field(ref x.forceDisabled, write, ref value);
                case "forceHidden": return Field(ref x.forceHidden, write, ref value);
                case "isDummyChoiceDialogue": return Field(ref x.isDummyChoiceDialogue, write, ref value);
                case "startAction": return Field(ref x.startAction, write, ref value);
                case "endAction": return Field(ref x.endAction, write, ref value);
                case "endActionDelay": return Field(ref x.endActionDelay, write, ref value);
                case "isEndActionExecuted": return Field(ref x.isEndActionExecuted, write, ref value);
                case "priority": return Field(ref x.priority, write, ref value);
                case "isMainDialog": return Field(ref x.isMainDialog, write, ref value);
                case "nextDialogue": return Field(ref x.nextDialogue, write, ref value);
                case "choices": return Field(ref x.choices, write, ref value);
                default: return false;
            }
        }

        internal static bool Access(object target, string name, bool write, ref object value)
        {
            if (target.GetType() == typeof(StoreClient))
            {
                var client = (StoreClient)target;
                return StoreClient1(client, name, write, ref value) ||
                    StoreClient2(client, name, write, ref value) ||
                    StoreClient3(client, name, write, ref value) ||
                    StoreClient4(client, name, write, ref value) ||
                    StoreClient5(client, name, write, ref value);
            }
            if (target.GetType() == typeof(Dialogue))
            {
                var dialogue = (Dialogue)target;
                return Dialogue1(dialogue, name, write, ref value);
            }
            return false;
        }
    }
}
