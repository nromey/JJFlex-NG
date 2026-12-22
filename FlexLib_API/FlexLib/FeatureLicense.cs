using Flex.UiWpfFramework.Mvvm;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Flex.Smoothlake.FlexLib
{

    public record Feature(string FeatureName, bool FeatureEnabled, FeatureStatusReason FeatureStatusReason)
    {
        // The radio's name for the alpha-program entitlement.
        private const string ALPHA_FEATURE_NAME = "alpha";

        // Owning license, used to resolve the generic gate message from the current subscription
        // state. Read live (not captured) so the message stays correct as subscription status changes.
        // As a declared field it IS compared by the record's synthesized Equals/GetHashCode, but that's
        // benign here: all of a radio's features share that radio's single FeatureLicense instance, so
        // two same-radio features with equal positional values still compare equal.
        private readonly FeatureLicense _license;

        public Feature(string featureName, bool featureEnabled, FeatureStatusReason featureStatusReason, FeatureLicense license)
            : this(featureName, featureEnabled, featureStatusReason)
        {
            _license = license;
        }

        // Tooltip generated upon feature instantiation. If disabled, a tooltip is set based on the reason
        public string FeatureGatedMessage => FeatureEnabled ? null :
            FeatureStatusReason switch
            {
                FeatureStatusReason.LicenseFile => IsAlphaProgram ? "This feature is not available" : "Purchase this feature!",

                FeatureStatusReason.Plus => "Get SmartSDR+ to use this feature!",

                FeatureStatusReason.Ea => "Get SmartSDR+ Early Access to use this feature!",

                // BuiltIn / Unknown: the radio didn't name a specific tier, so point the user at their
                // next upgrade step based on what they already hold.
                _ => UpgradePathGatedMessage
            };

        // Already on a paid tier (SmartSDR+ or Early Access) -> next step is Early Access;
        // otherwise the entry point is SmartSDR+.
        private string UpgradePathGatedMessage =>
            (_license != null && (_license.IsSmartSDRPlus || _license.IsSmartSDRPlusEA))
                ? "Get SmartSDR+ Early Access to use this feature!"
                : "Get SmartSDR+ to use this feature!";

        /// <summary>
        /// True when this feature is enabled by an entitlement the radio keeps regardless of
        /// subscription status: purchased outright (license file) or earned through a SmartSDR+ /
        /// Early Access subscription, which the radio retains after the subscription lapses.
        /// False for version-entitled features (BuiltIn), which come with the radio's licensed
        /// SmartSDR version rather than being individually unlocked.
        /// </summary>
        public bool IsPermanent => FeatureEnabled &&
            (FeatureStatusReason == FeatureStatusReason.LicenseFile ||
             FeatureStatusReason == FeatureStatusReason.Plus ||
             FeatureStatusReason == FeatureStatusReason.Ea);

        /// <summary>
        /// True for the alpha-program entitlement. The radio grants it through the license file,
        /// the same mechanism as a purchased feature, so it is indistinguishable from one by reason
        /// alone and reads as permanent. Alpha access is temporary and can be withdrawn, so callers
        /// presenting features as owned or included must exclude it.
        /// </summary>
        public bool IsAlphaProgram => FeatureName == ALPHA_FEATURE_NAME;
    }

    public enum FeatureStatusReason
    {
        LicenseFile,
        Plus,
        Ea,
        BuiltIn,
        Unknown
    }

    public class FeatureLicense : ObservableObject
    {
        private Radio _radio;

        // Feature status messages arrive on the radio's status-parse thread while consumers read
        // from the UI thread, so the map is only touched under this lock and Features hands out
        // a snapshot copy.
        private readonly object _featuresLock = new object();
        private readonly Dictionary<string, Feature> _featuresByName = new Dictionary<string, Feature>();

        public FeatureLicense(Radio radio)
        {
            _radio = radio;
        }

        /// <summary>
        /// Snapshot of every feature the radio has reported, enabled or not, keyed off the
        /// radio's own feature names (lowercase snake_case, e.g. "noise_reduction"). Includes
        /// feature names this client version does not recognize, so newer firmware's features
        /// still appear. Raises PropertyChanged as feature status messages are parsed.
        /// </summary>
        public List<Feature> Features
        {
            get
            {
                lock (_featuresLock)
                {
                    return _featuresByName.Values.ToList();
                }
            }
        }

        private FeatureStatusReason FeatureStatusStrToEnum(string featureStatus)
        {
            switch (featureStatus.ToLower())
            {
                case "license_file":
                    return FeatureStatusReason.LicenseFile;
                case "ea":
                    return FeatureStatusReason.Ea;
                case "plus":
                    return FeatureStatusReason.Plus;
                case "built_in":
                    return FeatureStatusReason.BuiltIn;
                default:
                    return FeatureStatusReason.Unknown;
            }
        }

        private void ParseLicenseFeature(string feature)
        {
            string[] attributes = feature?.Split(' ');
            if (attributes is null || attributes.Length < 3)
            {
                Debug.WriteLine($"FeatureLicense::ParseLicenseFeature: Malformed feature status message. Usage: feature name=<name> enabled=<0|1> reason=<reason>");
                return;
            }

            string featureName = attributes.FirstOrDefault(t => t.StartsWith("name="))?.Split('=')[1];
            string featureEnabled = attributes.FirstOrDefault(t => t.StartsWith("enabled="))?.Split('=')[1];
            string featureReason = attributes.FirstOrDefault(t => t.StartsWith("reason="))?.Split('=')[1];

            if (featureName is null || featureEnabled is null || featureReason is null)
            {
                Debug.WriteLine($"FeatureLicense::ParseLicenseFeature: Malformed feature status message. Usage: feature name=<name> enabled=<0|1> reason=<reason>");
                return;
            }

            if (!uint.TryParse(featureEnabled, out uint enabled) || enabled > 1)
            {
                Debug.WriteLine($"FeatureLicense::ParseLicenseFeature: Invaid value {enabled}");
                return;
            }

            Feature parsed = new Feature(featureName, enabled == 1, FeatureStatusStrToEnum(featureReason), this);

            // Every reported feature goes in the collection, including names this client version
            // doesn't recognize — newer firmware may report features added after this client
            // shipped, and dropping them would make the unlocked-features list under-report.
            lock (_featuresLock)
            {
                _featuresByName[featureName] = parsed;
            }
            RaisePropertyChanged(nameof(Features));

            switch (featureName)
            {
                case "alpha":
                    {
                        _licenseFeatAlpha = parsed;
                        RaisePropertyChanged(nameof(LicenseFeatAlpha));
                        break;
                    }

                case "auto_tune":
                    {
                        _licenseFeatAutotune = parsed;
                        RaisePropertyChanged(nameof(LicenseFeatAutotune));
                        break;
                    }

                case "digital_voice_keyer":
                    {
                        _licenseFeatDVK = parsed;
                        RaisePropertyChanged(nameof(LicenseFeatDVK));
                        break;
                    }

                case "div_esc":
                    {
                        _licenseFeatDivEsc = parsed;
                        RaisePropertyChanged(nameof(LicenseFeatDivEsc));
                        break;
                    }

                case "multiflex":
                    {
                        _licenseFeatMultiflex = parsed;
                        RaisePropertyChanged(nameof(LicenseFeatMultiflex));
                        break;
                    }

                case "navtex_wf":
                    {
                        _licenseFeatNAVTEX = parsed;
                        RaisePropertyChanged(nameof(LicenseFeatNAVTEX));
                        break;
                    }

                case "noise_floor":
                    {
                        _licenseFeatNoiseFloor = parsed;
                        RaisePropertyChanged(nameof(LicenseFeatNoiseFloor));
                        break;
                    }

                case "noise_reduction":
                    {
                        _licenseFeatNoiseReduction = parsed;
                        RaisePropertyChanged(nameof(LicenseFeatNoiseReduction));
                        break;
                    }

                case "smartlink":
                    {
                        _licenseFeatSmartlink = parsed;
                        RaisePropertyChanged(nameof(LicenseFeatSmartlink));
                        break;
                    }

                case "wfp":
                    {
                        _licenseFeatWfp = parsed;
                        RaisePropertyChanged(nameof(LicenseFeatWFP));
                        break;
                    }

                case "rapidm_logging":
                    {
                        _licenseFeatRapidmLogging = parsed;
                        RaisePropertyChanged(nameof(LicenseFeatRapidmLogging));
                        break;
                    }

                case "rapidm_modem_option":
                    {
                        _licenseFeatRapidmModemOption = parsed;
                        RaisePropertyChanged(nameof(LicenseFeatRapidmModemOption));
                        break;
                    }

                case "rapidm_single":
                    {
                        _licenseFeatRapidmSingle = parsed;
                        RaisePropertyChanged(nameof(LicenseFeatRapidmSingle));
                        break;
                    }

                case "rapidm_dual":
                    {
                        _licenseFeatRapidmDual = parsed;
                        RaisePropertyChanged(nameof(LicenseFeatRapidmDual));
                        break;
                    }

                case "panadapter_visuals":
                    {
                        _licenseFeatPanadapterVisuals = parsed;
                        RaisePropertyChanged(nameof(LicenseFeatPanadapterVisuals));
                        break;
                    }

                case "filter_preset_conf":
                    {
                        _licenseFeatFilterPresetConf = parsed;
                        RaisePropertyChanged(nameof(LicenseFeatFilterPresetConf));
                        break;
                    }

                case "auto_agc_t":
                    {
                        _licenseFeatAutoAgcT = parsed;
                        RaisePropertyChanged(nameof(LicenseFeatAutoAgcT));
                        break;
                    }

                case "autodx":
                    {
                        _licenseFeatAutoDX = parsed;
                        RaisePropertyChanged(nameof(LicenseFeatAutoDX));
                        break;
                    }

                default:
                    {
                        Debug.WriteLine($"FeatureLicense::ParseLicenseFeature: Unrecognized feature name ({featureName}) — carried in Features only");
                        break;
                    }
            }
        }

        private void ParseLicenseSubscription(string subscription)
        {
            string[] words = subscription.ToLower().Split(' ');
            if (words.Length < 2)
            {
                Debug.WriteLine($"FeatureLicense::ParseLicenseFeaturesStatus: Incorrect number of arguments. Usage: license subscription name=<subscription name> expiration=<expiration date>");
                return;
            }

            string subscriptionName = words.FirstOrDefault(t => t.StartsWith("name"))?.Split('=')[1];
            string expirationDate = words.FirstOrDefault(t => t.StartsWith("expiration"))?.Split('=')[1];

            if (subscriptionName is null || expirationDate is null)
            {
                Debug.WriteLine($"FeatureLicense::ParseLicenseFeaturesStatus: Invalid key/value pair. Usage: license subscription name=<subscription name> expiration=<expiration date>");
                return;
            }

            if (subscriptionName == "smartsdr+")
            {
                if (!DateTime.TryParse(expirationDate, out DateTime temp))
                {
                    Debug.WriteLine($"FeatureLicense::ParseLicenseStatus: Invalid expiration date ({temp})");
                    return;
                }

                // IsSmartSDRPlus will only be set to trur if the SmartSDR+ license is NOT expired.
                // We need to do this here for now since we expect there may be multiple subscription status messages of any kind (SSDR+ / EA),
                // and we only want to show a user's active (non-expired) subscription in the license info panel
                IsSmartSDRPlus = (temp - DateTime.Now).TotalDays > 0;
                SsdrPlusExpiration = temp;
            }

            else if (subscriptionName == "smartsdr+_early_access")
            {
                if (!DateTime.TryParse(expirationDate, out DateTime temp))
                {
                    Debug.WriteLine($"FeatureLicense::ParseLicenseStatus: Invalid expiration date ({temp})");
                    return;
                }
                // See comment in SmartSDR+ snippet above
                IsSmartSDRPlusEA = (temp - DateTime.Now).TotalDays > 0;
                SsdrEarlyAccessExpiration = temp;
            }

            else
            {
                // invalid subscription name
                Debug.WriteLine($"FeatureLicense::ParseLicenseFeaturesStatus: Invalid subscription name");
                return;
            }

        }

        public void ParseLicenseStatus(string s)
        {
            s = s.ToLower();
            string[] words = s.Split(' ');

            if (words.Length == 0) return;

            if (words[0] == "feature")
            {
                ParseLicenseFeature(s.Substring("feature ".Length));
                return;
            }

            if (words[0] == "subscription")
            {
                ParseLicenseSubscription(s.Substring("subscription ".Length));
                return;
            }

            foreach (string kv in words)
            {
                string[] tokens = kv.Split('=');

                if (tokens.Length != 2)
                {
                    if (!string.IsNullOrEmpty(kv)) Debug.WriteLine($"FeatureLicense::ParseLicenseStatus: Invalid key/value pair ({kv})");
                    continue;
                }

                string key = tokens[0];
                string value = tokens[1];

                switch (key)
                {
                    case "radio_id":
                        {
                            if (string.IsNullOrEmpty(value))
                            {
                                Debug.WriteLine($"FeatureLicense::ParseLicenseStatus: radio_id is empty");
                                continue;
                            }

                            _radioID = value.ToUpper();
                            RaisePropertyChanged(nameof(RadioID));
                            break;
                        }

                    case "issued":
                        {
                            if (!DateTime.TryParse(value, out DateTime temp))
                            {
                                Debug.WriteLine($"FeatureLicense::ParseLicenseStatus - license issued: Invalid value ({kv})");
                                continue;
                            }

                            _licenseIssueDate = temp;
                            RaisePropertyChanged(nameof(LicenseIssueDate));
                            break;
                        }

                    case "last_refreshed_date":
                        {
                            if (!DateTime.TryParse(value, out DateTime temp))
                            {
                                Debug.WriteLine($"FeatureLicense::ParseLicenseStatus - last license refreshed: Invalid value ({kv})");
                                continue;
                            }

                            _licenseLastRefreshDate = temp;
                            RaisePropertyChanged(nameof(LicenseLastRefreshDate));
                            break;
                        }

                    case "highest_major_version":
                        {
                            if (!int.TryParse(new string(value.Where(char.IsDigit).ToArray()), out int temp))
                            {
                                Debug.WriteLine($"FeatureLicense::ParseLicenseStatus - highest major version: Invalid value ({kv})");
                                continue;
                            }

                            _licenseHighestMajorVersion = temp;
                            RaisePropertyChanged(nameof(LicenseHighestMajorVersion));
                            break;
                        }

                    case "region":
                        {
                            if (string.IsNullOrEmpty(value))
                            {
                                Debug.WriteLine($"FeatureLicense::ParseLicenseStatus: region is empty");
                                continue;
                            }

                            _licenseRegion = value;
                            RaisePropertyChanged(nameof(LicenseRegion));
                            break;
                        }

                }

            }

        }

        private string _radioID = string.Empty;
        public string RadioID
        {
            get => _radioID;
            set
            {
                if (_radioID == value) return;
                _radioID = value;
                RaisePropertyChanged(nameof(RadioID));
            }
        }

        private DateTime _licenseIssueDate = DateTime.MaxValue;
        public DateTime LicenseIssueDate
        {
            get => _licenseIssueDate;
            set
            {
                if (_licenseIssueDate == value) return;
                _licenseIssueDate = value;
                RaisePropertyChanged(nameof(LicenseIssueDate));
            }
        }

        private DateTime _licenseLastRefreshDate = DateTime.MaxValue;
        public DateTime LicenseLastRefreshDate
        {
            get => _licenseLastRefreshDate;
            set
            {
                if (_licenseLastRefreshDate == value) return;
                _licenseLastRefreshDate = value;
                RaisePropertyChanged(nameof(LicenseLastRefreshDate));
            }
        }

        private int _licenseHighestMajorVersion;
        public int LicenseHighestMajorVersion
        {
            get => _licenseHighestMajorVersion;
            set
            {
                if (_licenseHighestMajorVersion == value) return;
                _licenseHighestMajorVersion = value;
                RaisePropertyChanged(nameof(LicenseHighestMajorVersion));
            }
        }

        private string _licenseRegion = string.Empty;
        public string LicenseRegion
        {
            get => _licenseRegion;
            set
            {
                if (_licenseRegion == value) return;
                _licenseRegion = value;
                RaisePropertyChanged(nameof(LicenseRegion));
            }
        }

        private Feature _licenseFeatAlpha;
        public Feature LicenseFeatAlpha
        {
            get => _licenseFeatAlpha;
            set
            {
                if (_licenseFeatAlpha == value) return;
                _licenseFeatAlpha = value;
                RaisePropertyChanged(nameof(LicenseFeatAlpha));
            }
        }

        private Feature _licenseFeatSmartlink;
        public Feature LicenseFeatSmartlink
        {
            get => _licenseFeatSmartlink;
            set
            {
                if (_licenseFeatSmartlink == value) return;
                _licenseFeatSmartlink = value;
                RaisePropertyChanged(nameof(LicenseFeatSmartlink));
            }
        }

        private Feature _licenseFeatMultiflex;
        public Feature LicenseFeatMultiflex
        {
            get => _licenseFeatMultiflex;
            set
            {
                if (_licenseFeatMultiflex == value) return;
                _licenseFeatMultiflex = value;
                RaisePropertyChanged(nameof(LicenseFeatMultiflex));
            }
        }

        private Feature _licenseFeatNAVTEX;
        public Feature LicenseFeatNAVTEX
        {
            get => _licenseFeatNAVTEX;
            set
            {
                if (_licenseFeatNAVTEX == value) return;
                _licenseFeatNAVTEX = value;
                RaisePropertyChanged(nameof(LicenseFeatNAVTEX));
            }
        }

        private Feature _licenseFeatWfp;
        public Feature LicenseFeatWFP
        {
            get => _licenseFeatWfp;
            set
            {
                if (_licenseFeatWfp == value) return;
                _licenseFeatWfp = value;
                RaisePropertyChanged(nameof(LicenseFeatWFP));
            }
        }

        private Feature _licenseFeatNoiseFloor;
        public Feature LicenseFeatNoiseFloor
        {
            get => _licenseFeatNoiseFloor;
            set
            {
                if (_licenseFeatNoiseFloor == value) return;
                _licenseFeatNoiseFloor = value;
                RaisePropertyChanged(nameof(LicenseFeatNoiseFloor));
            }
        }

        private Feature _licenseFeatNoiseReduction;
        public Feature LicenseFeatNoiseReduction
        {
            get => _licenseFeatNoiseReduction;
            set
            {
                if (_licenseFeatNoiseReduction == value) return;
                _licenseFeatNoiseReduction = value;
                RaisePropertyChanged(nameof(LicenseFeatNoiseReduction));
            }
        }

        private Feature _licenseFeatDVK;
        public Feature LicenseFeatDVK
        {
            get => _licenseFeatDVK;
            set
            {
                if (_licenseFeatDVK == value) return;
                _licenseFeatDVK = value;
                RaisePropertyChanged(nameof(LicenseFeatDVK));
            }
        }

        private Feature _licenseFeatAutotune;
        public Feature LicenseFeatAutotune
        {
            get => _licenseFeatAutotune;
            set
            {
                if (_licenseFeatAutotune == value) return;
                _licenseFeatAutotune = value;
                RaisePropertyChanged(nameof(LicenseFeatAutotune));
            }
        }

        private Feature _licenseFeatDivEsc;
        public Feature LicenseFeatDivEsc
        {
            get => _licenseFeatDivEsc;
            set
            {
                if (_licenseFeatDivEsc == value) return;
                _licenseFeatDivEsc = value;
                RaisePropertyChanged(nameof(LicenseFeatDivEsc));
            }
        }

        private Feature _licenseFeatRapidmLogging;
        public Feature LicenseFeatRapidmLogging
        {
            get => _licenseFeatRapidmLogging;
            set
            {
                if (_licenseFeatRapidmLogging == value) return;
                _licenseFeatRapidmLogging = value;
                RaisePropertyChanged(nameof(LicenseFeatRapidmLogging));
            }
        }

        private Feature _licenseFeatRapidmModemOption;
        public Feature LicenseFeatRapidmModemOption
        {
            get => _licenseFeatRapidmModemOption;
            set
            {
                if (_licenseFeatRapidmModemOption == value) return;
                _licenseFeatRapidmModemOption = value;
                RaisePropertyChanged(nameof(LicenseFeatRapidmModemOption));
            }
        }

        private Feature _licenseFeatRapidmSingle;
        /// <summary>Entitlement status of the RapidM single-modem feature.</summary>
        public Feature LicenseFeatRapidmSingle
        {
            get => _licenseFeatRapidmSingle;
            set
            {
                if (_licenseFeatRapidmSingle == value) return;
                _licenseFeatRapidmSingle = value;
                RaisePropertyChanged(nameof(LicenseFeatRapidmSingle));
            }
        }

        private Feature _licenseFeatRapidmDual;
        /// <summary>Entitlement status of the RapidM dual-modem feature.</summary>
        public Feature LicenseFeatRapidmDual
        {
            get => _licenseFeatRapidmDual;
            set
            {
                if (_licenseFeatRapidmDual == value) return;
                _licenseFeatRapidmDual = value;
                RaisePropertyChanged(nameof(LicenseFeatRapidmDual));
            }
        }

        private Feature _licenseFeatPanadapterVisuals;
        public Feature LicenseFeatPanadapterVisuals
        {
            get => _licenseFeatPanadapterVisuals;
            set
            {
                if (_licenseFeatPanadapterVisuals == value) return;
                _licenseFeatPanadapterVisuals = value;
                RaisePropertyChanged(nameof(LicenseFeatPanadapterVisuals));
            }
        }

        private Feature _licenseFeatFilterPresetConf;
        public Feature LicenseFeatFilterPresetConf
        {
            get => _licenseFeatFilterPresetConf;
            set
            {
                if (_licenseFeatFilterPresetConf == value) return;
                _licenseFeatFilterPresetConf = value;
                RaisePropertyChanged(nameof(LicenseFeatFilterPresetConf));
            }
        }

        private Feature _licenseFeatAutoAgcT;
        public Feature LicenseFeatAutoAgcT
        {
            get => _licenseFeatAutoAgcT;
            set
            {
                if (_licenseFeatAutoAgcT == value) return;
                _licenseFeatAutoAgcT = value;
                RaisePropertyChanged(nameof(LicenseFeatAutoAgcT));
            }
        }

        private Feature _licenseFeatAutoDX;
        /// <summary>Entitlement status of the AutoDX CW QSO controller feature.</summary>
        public Feature LicenseFeatAutoDX
        {
            get => _licenseFeatAutoDX;
            set
            {
                if (_licenseFeatAutoDX == value) return;
                _licenseFeatAutoDX = value;
                RaisePropertyChanged(nameof(LicenseFeatAutoDX));
            }
        }

        private bool _isSmartSDRPlus;
        public bool IsSmartSDRPlus
        {
            get => _isSmartSDRPlus;
            set
            {
                if (value == _isSmartSDRPlus) return;
                _isSmartSDRPlus = value;
                RaisePropertyChanged(nameof(IsSmartSDRPlus));
            }
        }

        private bool _isSmartSDRPlusEA;
        public bool IsSmartSDRPlusEA
        {
            get => _isSmartSDRPlusEA;
            set
            {
                if (value == _isSmartSDRPlusEA) return;
                _isSmartSDRPlusEA = value;
                RaisePropertyChanged(nameof(IsSmartSDRPlusEA));
            }
        }

        private DateTime _ssdrPlusExpiration = DateTime.MinValue;
        public DateTime SsdrPlusExpiration
        {
            get => _ssdrPlusExpiration;
            set
            {
                if (_ssdrPlusExpiration == value) return;
                _ssdrPlusExpiration = value;
                RaisePropertyChanged(nameof(SsdrPlusExpiration));
            }
        }

        private DateTime _ssdrEarlyAccessExpiration;
        public DateTime SsdrEarlyAccessExpiration
        {
            get => _ssdrEarlyAccessExpiration;
            set
            {
                if (_ssdrEarlyAccessExpiration == value) return;
                _ssdrEarlyAccessExpiration = value;
                RaisePropertyChanged(nameof(SsdrEarlyAccessExpiration));
            }
        }

        public void SendFeatureLicenseCommand(string cmd)
        {
            _radio.SendCommand(cmd);
        }
    }
}
