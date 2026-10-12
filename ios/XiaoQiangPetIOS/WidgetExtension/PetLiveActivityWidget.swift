import ActivityKit
import SwiftUI
import WidgetKit

struct PetLiveActivityWidget: Widget {
    var body: some WidgetConfiguration {
        ActivityConfiguration(for: PetActivityAttributes.self) { context in
            HStack(spacing: 12) {
                Image("WidgetPet")
                    .resizable()
                    .scaledToFit()
                    .frame(width: 72, height: 72)
                VStack(alignment: .leading, spacing: 4) {
                    Text(context.attributes.petName).font(.headline)
                    Text(context.state.message).font(.caption).lineLimit(2)
                    HStack(spacing: 12) {
                        Label("\(context.state.hunger)", systemImage: "fork.knife")
                        Label("\(context.state.energy)", systemImage: "bolt.fill")
                    }
                    .font(.caption2)
                    .foregroundStyle(.secondary)
                }
                Spacer()
            }
            .padding(.horizontal)
            .activityBackgroundTint(Color(red: 0.91, green: 0.96, blue: 0.95))
            .activitySystemActionForegroundColor(.primary)
        } dynamicIsland: { context in
            DynamicIsland {
                DynamicIslandExpandedRegion(.leading) {
                    Image("WidgetPet").resizable().scaledToFit().frame(width: 48, height: 48)
                }
                DynamicIslandExpandedRegion(.trailing) {
                    VStack(alignment: .trailing) {
                        Label("\(context.state.hunger)", systemImage: "fork.knife")
                        Label("\(context.state.energy)", systemImage: "bolt.fill")
                    }
                    .font(.caption2)
                }
                DynamicIslandExpandedRegion(.bottom) {
                    Text(context.state.message).font(.caption).lineLimit(2)
                }
            } compactLeading: {
                Image(systemName: "pawprint.fill").foregroundStyle(.orange)
            } compactTrailing: {
                Text("\(context.state.energy)").font(.caption2.monospacedDigit())
            } minimal: {
                Image(systemName: "pawprint.fill").foregroundStyle(.orange)
            }
        }
    }
}

