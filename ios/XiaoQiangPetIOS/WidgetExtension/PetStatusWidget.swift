import AppIntents
import SwiftUI
import WidgetKit

struct PetWidgetEntry: TimelineEntry {
    let date: Date
    let data: PetData
}

struct PetWidgetProvider: TimelineProvider {
    func placeholder(in context: Context) -> PetWidgetEntry {
        PetWidgetEntry(date: Date(), data: PetData())
    }

    func getSnapshot(in context: Context, completion: @escaping (PetWidgetEntry) -> Void) {
        completion(PetWidgetEntry(date: Date(), data: PetPersistence.load()))
    }

    func getTimeline(in context: Context, completion: @escaping (Timeline<PetWidgetEntry>) -> Void) {
        let entry = PetWidgetEntry(date: Date(), data: PetPersistence.load())
        completion(Timeline(entries: [entry], policy: .after(Date().addingTimeInterval(15 * 60))))
    }
}

struct PetStatusWidget: Widget {
    let kind = "PetStatusWidget"

    var body: some WidgetConfiguration {
        StaticConfiguration(kind: kind, provider: PetWidgetProvider()) { entry in
            PetWidgetView(entry: entry)
                .containerBackground(Color(red: 0.91, green: 0.96, blue: 0.95), for: .widget)
        }
        .configurationDisplayName("小强的状态")
        .description("看看小强的心情，也可以直接喂食。")
        .supportedFamilies([.systemSmall, .systemMedium])
    }
}

private struct PetWidgetView: View {
    @Environment(\.widgetFamily) private var family
    let entry: PetWidgetEntry

    var body: some View {
        if family == .systemSmall {
            VStack(spacing: 3) {
                Image("WidgetPet")
                    .resizable()
                    .scaledToFit()
                    .frame(height: 76)
                Text(entry.data.profile.name).font(.headline)
                Button(intent: FeedPetIntent()) {
                    Label("喂食", systemImage: "fork.knife")
                }
                .buttonStyle(.plain)
                .font(.caption)
                .tint(.orange)
            }
        } else {
            HStack(spacing: 12) {
                Image("WidgetPet")
                    .resizable()
                    .scaledToFit()
                    .frame(width: 108)
                VStack(alignment: .leading, spacing: 8) {
                    Text(entry.data.profile.name).font(.headline)
                    WidgetMetric(title: "心情", value: entry.data.vitals.mood, color: .pink)
                    WidgetMetric(title: "饥饿", value: entry.data.vitals.hunger, color: .orange)
                    Button(intent: FeedPetIntent()) {
                        Label("给我一点吃的", systemImage: "fork.knife")
                    }
                    .buttonStyle(.plain)
                    .font(.caption.bold())
                    .tint(.orange)
                }
            }
        }
    }
}

private struct WidgetMetric: View {
    let title: String
    let value: Double
    let color: Color

    var body: some View {
        HStack(spacing: 5) {
            Text(title).font(.caption2).frame(width: 26, alignment: .leading)
            ProgressView(value: value, total: 100).tint(color)
        }
    }
}

struct FeedPetIntent: AppIntent {
    static let title: LocalizedStringResource = "喂食"
    static let description = IntentDescription("给小强喂食并改善心情。")

    func perform() async throws -> some IntentResult {
        var data = PetPersistence.load()
        data.vitals.hunger = (data.vitals.hunger - 26).clamped(to: 0...100)
        data.vitals.mood = (data.vitals.mood + 4).clamped(to: 0...100)
        data.vitals.bond = (data.vitals.bond + 0.8).clamped(to: 0...100)
        data.vitals.interactionCount += 1
        PetPersistence.save(data)
        WidgetCenter.shared.reloadAllTimelines()
        return .result()
    }
}

