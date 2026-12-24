module SketchupLink
  # Colors of PanelContainers. A panel is painted with the color of the container that
  # directly contains it; panels at the model root use DEFAULT_COLOR.
  # Colors are stored as '#RRGGBB' or 'R,G,B'.
  module PanelColor
    DEFAULT_COLOR = '#BDBDBD'.freeze
    RGB_PATTERN = /\A(\d{1,3}),(\d{1,3}),(\d{1,3})\z/.freeze

    # Class methods for PanelContainer (extend): automatic colors with golden-angle hue
    # steps, so neighbouring containers differ.
    attr_writer :auto_color_index

    def auto_color_index
      @auto_color_index ||= 0
    end

    def next_auto_color
      hue = (auto_color_index * 137.508) % 360.0
      self.auto_color_index += 1
      PanelColor.hsl_to_hex(hue, 0.62, 0.52)
    end

    class << self
      def to_sketchup(color)
        color = DEFAULT_COLOR if color.nil? || color.empty?
        if color.start_with?('#')
          hex = color.delete_prefix('#')
          Sketchup::Color.new(hex[0, 2].to_i(16), hex[2, 2].to_i(16), hex[4, 2].to_i(16))
        else
          red, green, blue = color.split(',').map(&:to_i)
          Sketchup::Color.new(red, green, blue)
        end
      end

      # Value accepted by PanelContainer.new(color:): 'R,G,B' becomes [R, G, B].
      def to_input(color)
        match = RGB_PATTERN.match(color.to_s)
        match ? match.captures.map(&:to_i) : color
      end

      def hsl_to_hex(hue, saturation, lightness)
        chroma = (1.0 - (2.0 * lightness - 1.0).abs) * saturation
        segment = hue / 60.0
        second = chroma * (1.0 - (segment % 2.0 - 1.0).abs)

        red, green, blue =
          if segment < 1
            [chroma, second, 0.0]
          elsif segment < 2
            [second, chroma, 0.0]
          elsif segment < 3
            [0.0, chroma, second]
          elsif segment < 4
            [0.0, second, chroma]
          elsif segment < 5
            [second, 0.0, chroma]
          else
            [chroma, 0.0, second]
          end

        match = lightness - chroma / 2.0
        rgb = [red, green, blue].map { |component| ((component + match) * 255.0).round }
        format('#%02X%02X%02X', *rgb)
      end
    end
  end
end
