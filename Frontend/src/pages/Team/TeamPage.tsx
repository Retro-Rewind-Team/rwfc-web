import { For } from "solid-js";
import { Meta, Title } from "@solidjs/meta";
import { teamData } from "../../constants/teamData";
import { SECTION_COLORS } from "../../utils/constants";
import { useClipboard } from "../../hooks/useClipboard";
import { TeamMemberCard } from "../../components/ui";
import type { TeamMember } from "../../types/team";
import { Check, Heart } from "lucide-solid/icons/index";
import { TEAM_META } from "../../constants/pageMeta";

export default function TeamPage() {
    const { copiedText, copiedPosition, isVisible, copyToClipboard } = useClipboard();

    return (
        <div class="max-w-7xl mx-auto space-y-12">
            <Title>{TEAM_META.title}</Title>
            <Meta name="description" content={TEAM_META.description} />
            {/* Copied notification */}
            {copiedText() && (
                <div
                    class="fixed bg-slate-900 dark:bg-slate-700 text-white px-4 py-2 rounded-md shadow-lg z-50 transition-opacity duration-500 text-sm font-medium border-l-4 border-emerald-400 flex items-center gap-2"
                    style={{
                        left: `${copiedPosition().x}px`,
                        top: `${copiedPosition().y - 60}px`,
                        transform: "translateX(-50%)",
                        opacity: isVisible() ? 1 : 0,
                    }}
                >
                    <Check size={14} class="text-emerald-400 shrink-0" />
                    Copied {copiedText()}
                </div>
            )}

            {/* Header */}
            <div class="text-center">
                <div class="py-8">
                    <h1 class="text-5xl font-bold mb-3 text-gray-900 dark:text-white">
                        The Retro Rewind Team
                    </h1>
                    <p class="text-lg text-gray-600 dark:text-gray-400">
                        Meet the people who make Retro Rewind possible
                    </p>
                </div>
            </div>

            {/* Team Sections */}
            <For each={Object.entries(teamData)}>
                {([section, members]) => {
                    const sectionColor = SECTION_COLORS[section];
                    return (
                        <section class="space-y-8">
                            {/* Section Header */}
                            <div class="flex items-center justify-center gap-4">
                                <div class="flex-1 h-0.5 bg-gray-300 dark:bg-gray-700 max-w-xs"></div>
                                <h2
                                    class={`text-3xl font-bold ${sectionColor?.color || "text-gray-900 dark:text-white"} px-4`}
                                >
                                    {section}
                                </h2>
                                <div class="flex-1 h-0.5 bg-gray-300 dark:bg-gray-700 max-w-xs"></div>
                            </div>

                            {/* Grid layout */}
                            <div class="flex flex-wrap justify-center gap-6">
                                <For each={members}>
                                    {(member: TeamMember) => (
                                        <TeamMemberCard
                                            member={member}
                                            roleColor={SECTION_COLORS[section]}
                                            onCopy={copyToClipboard}
                                        />
                                    )}
                                </For>
                            </div>

                            {/* Team Retro Rewind WFC Support Buttons */}
                            {section === "Team Retro WFC" && (
                                <div class="flex justify-center mt-4">
                                    <a
                                        href="https://www.patreon.com/cw/RetroRewindMKW"
                                        target="_blank"
                                        rel="noopener noreferrer"
                                        class="bg-gray-950 hover:bg-black m-2 text-white font-semibold py-3 px-8 rounded-lg transition-colors inline-flex items-center gap-2"
                                    >
                                        <img
                                            src="patreon_symbol.svg"
                                            alt="patreon symbol"
                                            width="18"
                                            height="18"
                                        />
                                        Support Us On Patreon
                                    </a>
                                    <a
                                        href="https://ko-fi.com/RetroRewindMKW"
                                        target="_blank"
                                        rel="noopener noreferrer"
                                        class="bg-[#FF6433] hover:bg-orange-600 m-2 text-white font-semibold py-3 px-8 rounded-lg transition-colors inline-flex items-center gap-2"
                                    >
                                        <img
                                            src="kofi_symbol.svg"
                                            alt="kofi symbol"
                                            width="24"
                                            height="24"
                                        />
                                        Support Us On Ko-Fi
                                    </a>
                                </div>
                            )}

                            {/* Team WheelWizard Support Button */}
                            {section === "Team WheelWizard" && (
                                <div class="flex justify-center mt-4">
                                    <a
                                        href="https://ko-fi.com/wheelwizard"
                                        target="_blank"
                                        rel="noopener noreferrer"
                                        class="bg-purple-600 hover:bg-purple-700 text-white font-semibold py-3 px-8 rounded-lg transition-colors inline-flex items-center gap-2"
                                    >
                                        <Heart size={18} />
                                        Support Team WheelWizard
                                    </a>
                                </div>
                            )}
                        </section>
                    );
                }}
            </For>
        </div>
    );
}
